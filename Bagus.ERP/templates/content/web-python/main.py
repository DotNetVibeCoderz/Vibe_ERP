import hashlib
import hmac
import json
import os
import time
from html import escape
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import parse_qs

from erp import erp

PORT = int(os.environ.get("PORT", "5090"))
SECRET = os.environ.get("BAGUS_WEBHOOK_SECRET", "")
PAGE = """<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>Track your order</title><style>%s</style>
<h1>Track your order</h1><form method="post"><label>Order number <input name="number" required maxlength="40"></label><label>Customer code <input name="customer" required maxlength="40"></label><button>Show status</button></form>%s</html>"""
CSS = "body{font:16px/1.5 system-ui,sans-serif;max-width:34rem;margin:12vh auto;padding:0 1rem;color:#16203a}h1{font-size:1.5rem}form{display:grid;gap:.7rem}label{display:grid;gap:.2rem}input,button{font:inherit;padding:.6rem;border:1px solid #b9c2d6;border-radius:8px}button{background:#2b59c3;color:#fff;border:0}.result{margin-top:1.4rem;padding:1rem;border-radius:8px;background:#eef2fb}"
# Deliveries are repeated after a failure. Store the ids in your database when this app has more than one instance.
seen: dict[str, float] = {}


def first(type_: str, field: str, value: str):
    if not value:
        return None
    return next((x for x in erp.list(type_, take=5, filters={field: "=" + value})["items"] if str(x[field]).lower() == value.lower()), None)


def find_order(number: str, customer: str):
    """None when the number and the customer code do not belong together. Do not tell visitors which of the two was wrong."""
    order, partner = first("sales-orders", "docNo", number), first("partners", "code", customer)
    return order if order and partner and order["partnerId"] == partner["id"] else None


def accept(body: bytes, timestamp: str, signature: str) -> bool:
    if not SECRET or not timestamp.isdigit() or abs(time.time() - int(timestamp)) > 300:
        return False
    expected = "sha256=" + hmac.new(SECRET.encode(), timestamp.encode() + b"." + body, hashlib.sha256).hexdigest()
    if not hmac.compare_digest(expected.encode(), signature.encode()):
        return False
    for key in [k for k, at in list(seen.items()) if at < time.time() - 3600]:
        seen.pop(key, None)
    event = json.loads(body)
    if event["id"] not in seen:
        seen[event["id"]] = time.time()
        print(event["type"], event["data"], flush=True)
    return True


class Handler(BaseHTTPRequestHandler):
    def do_GET(self):
        if self.path == "/":
            self.reply(200, PAGE % (CSS, ""))
        else:
            self.reply(404)

    def do_POST(self):
        size = int(self.headers.get("Content-Length") or 0)
        if size > (1_000_000 if self.path == "/bagus" else 2000):
            return self.reply(413)
        body = self.rfile.read(size)
        if self.path == "/bagus":
            return self.reply(200 if accept(body, self.headers.get("X-Bagus-Timestamp", ""), self.headers.get("X-Bagus-Signature", "")) else 401)
        if self.path != "/":
            return self.reply(404)
        form = parse_qs(body.decode("utf-8", "replace"))
        order = find_order(form.get("number", [""])[0].strip(), form.get("customer", [""])[0].strip())
        text = f"Order <b>{escape(order['docNo'])}</b> of {escape(order['date'])}: <b>{escape(order['status'])}</b>" if order else "No order matches this number and customer code."
        self.reply(200, PAGE % (CSS, f'<p class="result">{text}</p>'))

    def reply(self, status: int, html: str = ""):
        data = html.encode()
        self.send_response(status)
        self.send_header("Content-Type", "text/html; charset=utf-8")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)


print(f"http://localhost:{PORT}", flush=True)
ThreadingHTTPServer(("localhost", PORT), Handler).serve_forever()
