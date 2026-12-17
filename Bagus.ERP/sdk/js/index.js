/** The server refused a request. `code` is stable; `message` is for people. */
export class BagusError extends Error {
  constructor(status, code, message, traceId) { super(message); this.name = "BagusError"; this.status = status; this.code = code; this.traceId = traceId; }
}

const query = q => { const s = Object.entries(q).filter(([, v]) => v !== undefined && v !== null && v !== "").map(([k, v]) => `${encodeURIComponent(k)}=${encodeURIComponent(v)}`).join("&"); return s ? "?" + s : ""; };
const sleep = ms => new Promise(r => setTimeout(r, ms));

export class BagusClient {
  #options; #token; #expires = 0; #pending;
  constructor(options) { this.#options = { maxRetries: 3, fetch: globalThis.fetch, ...options, baseUrl: options.baseUrl.replace(/\/+$/, "") }; if (options.token) { this.#token = options.token; this.#expires = Infinity; } }

  async list(type, { search, take, cursor, from, to, filters = {} } = {}) {
    return this.request("GET", type + query({ search, take, cursor, from, to, ...Object.fromEntries(Object.entries(filters).map(([k, v]) => ["f." + k, v])) }));
  }
  async *all(type, options = {}) {
    let cursor = options.cursor;
    do { const page = await this.list(type, { ...options, take: 200, cursor }); yield* page.items; cursor = page.nextCursor; } while (cursor);
  }
  get(type, id) { return this.request("GET", `${type}/${id}`); }
  create(type, record, { idempotencyKey } = {}) { return this.request("POST", type, record, { idempotencyKey }); }
  update(type, id, record) { return this.request("PUT", `${type}/${id}`, record); }
  deactivate(type, id) { return this.request("DELETE", `${type}/${id}`); }
  act(type, id, action, reason) { return this.request("POST", `${type}/${id}/${action}`, { reason }); }
  convert(type, id, target) { return this.request("POST", `${type}/${id}/convert/${target}`); }

  export(type, format = "xlsx") { return this.#file(`${type}/export?format=${format}`); }
  async import(type, fileName, data, { dryRun = false } = {}) {
    const form = new FormData(); form.append("file", new Blob([data]), fileName);
    const r = await this.#send("POST", `${type}/import?dryRun=${dryRun}`, form, { invalid: true });
    const body = await r.json(); if (!body.errors) throw this.#error(r.status, body); return body;
  }

  report(key, { from, to } = {}) { return this.request("GET", `reports/${key}${query({ from, to })}`); }
  exportReport(key, format = "xlsx", { from, to } = {}) { return this.#file(`reports/${key}/export${query({ format, from, to })}`); }
  dashboard(key, { from, to } = {}) { return this.request("GET", `dashboards/${key}${query({ from, to })}`); }
  exportDashboard(key, format = "pdf", { from, to } = {}) { return this.#file(`dashboards/${key}/export${query({ format, from, to })}`); }

  /** Any other endpoint under /api/v1. */
  async request(method, path, body, options) { const r = await this.#send(method, path, body, options); const text = await r.text(); return text ? JSON.parse(text) : undefined; }
  call(name, input = {}) { return this.request("POST", `functions/${encodeURIComponent(name)}`, input); }

  async #file(path) {
    const r = await this.#send("GET", path), d = r.headers.get("content-disposition") ?? "";
    const name = /filename\*=UTF-8''([^;]+)/i.exec(d)?.[1] ?? /filename="?([^";]+)/i.exec(d)?.[1] ?? "export";
    return { name: decodeURIComponent(name), contentType: r.headers.get("content-type") ?? "", data: new Uint8Array(await r.arrayBuffer()) };
  }
  #error(status, p) { return new BagusError(status, p?.title ?? "http_error", p?.detail ?? `The server answered ${status}.`, p?.traceId); }

  async #send(method, path, body, { idempotencyKey, invalid } = {}) {
    // Every POST carries a key, so a retry after a lost response cannot create a second record.
    const key = method === "POST" ? idempotencyKey ?? crypto.randomUUID() : undefined;
    let renewed = false;
    for (let attempt = 0; ; attempt++) {
      let r;
      const headers = { Authorization: `Bearer ${await this.#auth()}` };
      if (key) headers["Idempotency-Key"] = key;
      const form = body instanceof FormData;
      if (body !== undefined && !form) headers["Content-Type"] = "application/json";
      try { r = await this.#options.fetch(`${this.#options.baseUrl}/api/v1/${path}`, { method, headers, body: body === undefined ? undefined : form ? body : JSON.stringify(body) }); }
      catch (e) { if (attempt >= this.#options.maxRetries) throw e; }
      if (r) {
        if (r.ok || (invalid && r.status === 422)) return r;
        if (r.status === 401 && !renewed && !this.#options.token) { renewed = true; this.#expires = 0; attempt--; continue; }
        if (![429, 502, 503, 504].includes(r.status) || attempt >= this.#options.maxRetries) throw this.#error(r.status, await r.json().catch(() => null));
      }
      const after = Number(r?.headers.get("retry-after"));
      await sleep(after > 0 ? after * 1000 : 250 * 2 ** attempt + Math.random() * 100);
    }
  }

  async #auth() {
    if (Date.now() < this.#expires) return this.#token;
    return this.#pending ??= (async () => {
      const { clientId, clientSecret, userName, password, baseUrl, fetch } = this.#options;
      const r = await fetch(`${baseUrl}/api/token`, { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(clientId ? { grantType: "client_credentials", clientId, clientSecret } : { grantType: "password", userName, password }) });
      if (r.status === 429) throw new BagusError(429, "too_many_requests", "Too many sign-ins. Wait a minute and try again.");
      if (!r.ok) throw new BagusError(r.status, "unauthorized", "Sign-in failed. Check the credentials.");
      const t = await r.json(); this.#expires = Date.now() + (t.expiresIn - 60) * 1000; return this.#token = t.accessToken;
    })().finally(() => { this.#pending = undefined; });
  }
}
