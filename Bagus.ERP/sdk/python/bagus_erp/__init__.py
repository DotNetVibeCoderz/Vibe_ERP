"""Python client for the Bagus ERP API. Uses only the standard library."""
from __future__ import annotations

import json
import random
import re
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid
from dataclasses import dataclass
from datetime import date
from typing import Any, Iterator, Mapping, Optional, Union

__all__ = ["BagusClient", "BagusError", "File"]
DateLike = Union[date, str, None]


class BagusError(Exception):
    """The server refused a request. ``code`` is stable; the message is for people."""

    def __init__(self, status: int, code: str, message: str, trace_id: Optional[str] = None):
        super().__init__(message)
        self.status, self.code, self.trace_id = status, code, trace_id


@dataclass(frozen=True)
class File:
    name: str
    content_type: str
    data: bytes


def _query(q: Mapping[str, Any]) -> str:
    def text(v: Any) -> str:
        return str(v).lower() if isinstance(v, bool) else v.isoformat() if isinstance(v, date) else str(v)
    s = urllib.parse.urlencode({k: text(v) for k, v in q.items() if v not in (None, "")})
    return "?" + s if s else ""


class BagusClient:
    """Thread-safe. Use ``client_id`` and ``client_secret`` for integrations; user name and password only for personal scripts."""

    def __init__(self, base_url: str, *, client_id: Optional[str] = None, client_secret: Optional[str] = None, user_name: Optional[str] = None,
                 password: Optional[str] = None, token: Optional[str] = None, max_retries: int = 3, timeout: float = 60):
        self._base = base_url.rstrip("/")
        if not self._base.startswith(("http://", "https://")):
            raise ValueError("base_url must start with http:// or https://")
        self._login = ({"grantType": "client_credentials", "clientId": client_id, "clientSecret": client_secret} if client_id
                       else {"grantType": "password", "userName": user_name, "password": password})
        self._fixed, self._token, self._expires = token is not None, token, float("inf") if token else 0.0
        self._retries, self._timeout, self._lock = max_retries, timeout, threading.Lock()

    # Records and documents
    def list(self, type: str, *, search: Optional[str] = None, take: int = 50, cursor: Optional[str] = None, from_: DateLike = None, to: DateLike = None,
             filters: Optional[Mapping[str, Any]] = None) -> dict:
        q = {"search": search, "take": take, "cursor": cursor, "from": from_, "to": to, **{"f." + k: v for k, v in (filters or {}).items()}}
        return self.request("GET", type + _query(q))

    def all(self, type: str, **options: Any) -> Iterator[dict]:
        """Reads every page as you iterate."""
        options["take"] = 200
        while True:
            page = self.list(type, **options)
            yield from page["items"]
            options["cursor"] = page.get("nextCursor")
            if not options["cursor"]:
                return

    def get(self, type: str, id: str) -> dict:
        return self.request("GET", f"{type}/{id}")

    def create(self, type: str, record: Mapping[str, Any], *, idempotency_key: Optional[str] = None) -> dict:
        return self.request("POST", type, record, idempotency_key=idempotency_key)

    def update(self, type: str, id: str, record: Mapping[str, Any]) -> dict:
        """Send the record's ``version`` to detect changes made by others."""
        return self.request("PUT", f"{type}/{id}", record)

    def deactivate(self, type: str, id: str) -> None:
        self.request("DELETE", f"{type}/{id}")

    def act(self, type: str, id: str, action: str, reason: Optional[str] = None) -> dict:
        """Runs submit, approve, reject, post or cancel."""
        return self.request("POST", f"{type}/{id}/{action}", {"reason": reason})

    def convert(self, type: str, id: str, target: str) -> dict:
        """Creates the next document as a draft, for example an invoice from a delivery."""
        return self.request("POST", f"{type}/{id}/convert/{target}")

    # Files
    def export(self, type: str, format: str = "xlsx") -> File:
        return self._file(f"{type}/export{_query({'format': format})}")

    def import_(self, type: str, file_name: str, data: bytes, *, dry_run: bool = False) -> dict:
        """Imports .xlsx or .csv. Either every row is saved or none."""
        boundary = uuid.uuid4().hex
        name = re.sub(r'[\r\n"]', "_", file_name)
        body = f'--{boundary}\r\nContent-Disposition: form-data; name="file"; filename="{name}"\r\nContent-Type: application/octet-stream\r\n\r\n'.encode() + data + f"\r\n--{boundary}--\r\n".encode()
        try:
            return json.loads(self._send("POST", f"{type}/import{_query({'dryRun': dry_run})}", body, f"multipart/form-data; boundary={boundary}")[1])
        except BagusError as e:
            result = getattr(e, "body", None)
            if e.status == 422 and isinstance(result, dict) and "errors" in result:
                return result
            raise

    # Reports and dashboards
    def report(self, key: str, *, from_: DateLike = None, to: DateLike = None) -> dict:
        return self.request("GET", f"reports/{key}{_query({'from': from_, 'to': to})}")

    def export_report(self, key: str, format: str = "xlsx", *, from_: DateLike = None, to: DateLike = None) -> File:
        return self._file(f"reports/{key}/export{_query({'format': format, 'from': from_, 'to': to})}")

    def dashboard(self, key: str, *, from_: DateLike = None, to: DateLike = None) -> dict:
        return self.request("GET", f"dashboards/{key}{_query({'from': from_, 'to': to})}")

    def export_dashboard(self, key: str, format: str = "pdf", *, from_: DateLike = None, to: DateLike = None) -> File:
        return self._file(f"dashboards/{key}/export{_query({'format': format, 'from': from_, 'to': to})}")

    def call(self, function: str, input: Optional[Mapping[str, Any]] = None) -> Any:
        """Calls a function of the ERP or of a plugin."""
        return self.request("POST", "functions/" + urllib.parse.quote(function, safe=""), input or {})

    def request(self, method: str, path: str, body: Any = None, *, idempotency_key: Optional[str] = None) -> Any:
        """Any other endpoint under /api/v1."""
        data = None if body is None else json.dumps(body, default=str).encode()
        raw = self._send(method, path, data, "application/json", idempotency_key)[1]
        return json.loads(raw) if raw else None

    def _file(self, path: str) -> File:
        headers, data = self._send("GET", path)
        d = headers.get("Content-Disposition", "")
        m = re.search(r"filename\*=UTF-8''([^;]+)", d, re.I) or re.search(r'filename="?([^";]+)', d, re.I)
        return File(urllib.parse.unquote(m[1]) if m else "export", headers.get("Content-Type", ""), data)

    def _send(self, method: str, path: str, data: Optional[bytes] = None, content_type: Optional[str] = None, key: Optional[str] = None):
        # Every POST carries a key, so a retry after a lost response cannot create a second record.
        key = key or uuid.uuid4().hex if method == "POST" else None
        attempt, renewed = 0, False
        while True:
            headers = {"Authorization": f"Bearer {self._auth()}"}
            if key:
                headers["Idempotency-Key"] = key
            if data is not None and content_type:
                headers["Content-Type"] = content_type
            wait = 0.25 * 2 ** attempt + random.random() / 10
            try:
                with urllib.request.urlopen(urllib.request.Request(f"{self._base}/api/v1/{path}", data, headers, method=method), timeout=self._timeout) as r:
                    return r.headers, r.read()
            except urllib.error.HTTPError as e:
                with e:
                    raw = e.read()
                if e.code == 401 and not renewed and not self._fixed:
                    renewed, self._expires = True, 0.0
                    continue
                if e.code not in (429, 502, 503, 504) or attempt >= self._retries:
                    raise self._error(e.code, raw) from None
                after = e.headers.get("Retry-After", "")
                wait = float(after) if after.isdigit() else wait
            except (urllib.error.URLError, ConnectionError, TimeoutError):
                if attempt >= self._retries:
                    raise
            attempt += 1
            time.sleep(wait)

    @staticmethod
    def _error(status: int, raw: bytes) -> BagusError:
        try:
            p = json.loads(raw)
        except ValueError:
            p = {}
        p = p if isinstance(p, dict) else {}
        e = BagusError(status, p.get("title", "http_error"), p.get("detail", f"The server answered {status}."), p.get("traceId"))
        e.body = p  # type: ignore[attr-defined]
        return e

    def _auth(self) -> str:
        with self._lock:
            if time.monotonic() >= self._expires:
                request = urllib.request.Request(f"{self._base}/api/token", json.dumps(self._login).encode(), {"Content-Type": "application/json"})
                try:
                    with urllib.request.urlopen(request, timeout=self._timeout) as r:
                        t = json.loads(r.read())
                except urllib.error.HTTPError as e:
                    e.close()
                    if e.code == 429:
                        raise BagusError(429, "too_many_requests", "Too many sign-ins. Wait a minute and try again.") from None
                    raise BagusError(e.code, "unauthorized", "Sign-in failed. Check the credentials.") from None
                self._token, self._expires = t["accessToken"], time.monotonic() + t["expiresIn"] - 60
            return self._token  # type: ignore[return-value]
