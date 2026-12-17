// A till that keeps selling without a connection. A sale is first written to this device and only then sent. Each has a key of its own, and the
// server answers the same key with the same receipt, so sending twice never sells twice.
(() => {
  const $ = id => document.getElementById(id), store = localStorage, PRE = "till.sale.";
  const read = k => { try { return JSON.parse(store.getItem(k)); } catch { return null; } }, write = (k, v) => store.setItem(k, JSON.stringify(v));
  let catalog = read("till.catalog"), cart = [], cash = 0, receipt = null, online = navigator.onLine, signedOut = false, busy = false;
  const t = s => catalog?.texts[s] ?? s, money = n => Math.round(n).toLocaleString(catalog?.language ?? "id");
  const el = (tag, o = {}, ...kids) => { const e = Object.assign(document.createElement(tag), o); e.append(...kids.filter(k => k != null)); return e; };
  const sales = () => Object.keys(store).filter(k => k.startsWith(PRE)).map(read).filter(Boolean).sort((a, b) => a.at.localeCompare(b.at));
  const open = () => sales().filter(s => !s.sent);

  // Tax is rounded per line, like the server does it.
  const lineNet = l => Math.round(l.qty * l.item.price), lineTax = l => Math.round(lineNet(l) * l.item.taxRate + 1e-6);
  const sums = () => { const net = cart.reduce((s, l) => s + lineNet(l), 0), tax = cart.reduce((s, l) => s + lineTax(l), 0); return { net, tax, total: net + tax }; };
  const localDay = () => { const d = new Date(); return new Date(d - d.getTimezoneOffset() * 60000).toISOString().slice(0, 10); };
  const newKey = () => [...crypto.getRandomValues(new Uint8Array(16))].map(b => b.toString(16).padStart(2, "0")).join("");

  async function call(path, options) {
    const stop = new AbortController(), timer = setTimeout(() => stop.abort(), 15000);
    try {
      const r = await fetch("/api/v1" + path, { ...options, signal: stop.signal, credentials: "same-origin", redirect: "manual", headers: { "Content-Type": "application/json", ...(catalog ? { "Accept-Language": catalog.language } : {}), ...options?.headers } });
      online = true; signedOut = r.status === 401 || r.type === "opaqueredirect";
      return r;
    } catch { online = false; return null; } finally { clearTimeout(timer); }
  }

  async function load() {
    const r = await call("/pos/catalog");
    if (!r?.ok) return draw(), false;
    catalog = await r.json(); write("till.catalog", catalog);
    cart = cart.map(l => ({ ...l, item: catalog.items.find(i => i.id === l.item.id) ?? l.item }));
    draw(); return true;
  }

  async function send() {
    // One tab at a time; the server would cope with two, but the list would jump.
    if (navigator.locks) return navigator.locks.request("till-send", { ifAvailable: true }, l => l && sendAll());
    if (busy) return; busy = true; try { await sendAll(); } finally { busy = false; }
  }
  async function sendAll() {
    for (const s of open().filter(s => !s.error)) {
      const r = await call("/pos/checkout", { method: "POST", headers: { "Idempotency-Key": s.key }, body: JSON.stringify(s.sale) });
      if (!r || signedOut || r.status >= 500 || r.status === 429 || r.status === 409) break; // later
      if (r.ok) { const a = await r.json(); s.sent = true; s.number = a.invoiceNo; s.serverTotal = a.total; }
      else { const p = await r.json().catch(() => null); s.error = p?.detail || p?.title || `HTTP ${r.status}`; }
      write(PRE + s.key, s);
      if (receipt?.key === s.key) receipt = s;
    }
    // The last fifty that arrived stay for a reprint.
    sales().filter(s => s.sent).slice(0, -50).forEach(s => store.removeItem(PRE + s.key));
    draw();
  }

  function add(item) { receipt = null; const l = cart.find(x => x.item.id === item.id); if (l) l.qty++; else cart.push({ item, qty: 1 }); drawCart(); }
  function pay() {
    const s = sums(); if (!cart.length || cash < s.total) return;
    const key = newKey(), sale = { warehouseId: $("warehouse").value, cashAccountId: $("account").value, received: cash, key, date: localDay(), companyId: catalog.companyId, lines: cart.map(l => ({ itemId: l.item.id, qty: l.qty, unitPrice: l.item.price })) };
    const record = { key, at: new Date().toISOString(), sale, ...s, received: cash, cashier: catalog.cashier, lines: cart.map(l => ({ name: l.item.name, qty: l.qty, net: lineNet(l) })) };
    try { write(PRE + key, record); } catch (e) { $("notice").hidden = false; $("notice").textContent = String(e); return; } // storage full: the sale was not made
    receipt = record; cart = []; cash = 0; draw(); drawCart(); send();
  }

  function print(s) {
    const row = (a, b) => el("tr", {}, el("td", { textContent: a }), el("td", { textContent: b }));
    $("paper").replaceChildren(el("h1", { textContent: catalog.company }), el("p", { textContent: catalog.address ?? "" }), el("p", { textContent: catalog.taxId ? `NPWP ${catalog.taxId}` : "" }), el("p", { textContent: `${s.number ?? s.key.slice(0, 8).toUpperCase()} · ${new Date(s.at).toLocaleString(catalog.language)}` }), el("p", { textContent: `${t("Cashier")}: ${s.cashier}` }),
      el("table", {}, ...s.lines.map(l => row(`${l.qty} × ${l.name}`, money(l.net)))), el("table", {}, row(t("Subtotal"), money(s.net)), row(t("Tax"), money(s.tax)), row(t("Total"), money(s.total)), row(t("Cash received"), money(s.received)), row(t("Change"), money(s.received - s.total))), el("p", { textContent: t("Thank you") }));
    window.print();
  }

  // ---- what is on the screen
  function drawTiles() {
    const q = $("search").value.trim().toLowerCase(), list = catalog.items.filter(i => !q || i.name.toLowerCase().includes(q) || i.code.toLowerCase().includes(q) || i.barcode === q).slice(0, 60);
    $("tiles").replaceChildren(...list.map(i => el("button", { type: "button", onclick: () => add(i) }, el("small", { textContent: i.code }), el("b", { textContent: i.name }), el("span", { textContent: money(i.price) }))));
    if (!list.length) $("tiles").append(el("p", { className: "quiet", textContent: t("Nothing found") }));
  }
  function drawCart() {
    const box = $("cart"), s = sums();
    if (receipt) {
      box.replaceChildren(el("span", { className: "quiet", textContent: t("Change") }), el("strong", { className: "change", textContent: money(receipt.received - receipt.total) }), el("p", { textContent: `${t("Total")} ${money(receipt.total)} · ${receipt.number ?? t(receipt.error ? "Refused by the server" : "Waiting to be sent")}` }),
        el("button", { className: "main", type: "button", textContent: t("Next customer"), onclick: () => { receipt = null; drawCart(); $("search").focus(); } }), el("button", { className: "plain", type: "button", textContent: t("Print receipt"), onclick: () => print(receipt) }));
      return;
    }
    const change = (l, d) => { l.qty += d; if (l.qty <= 0) cart = cart.filter(x => x !== l); drawCart(); };
    const button = el("button", { className: "main", type: "button", textContent: t("Take payment"), onclick: pay }), input = el("input", { className: "cash", inputMode: "numeric", id: "cash", value: cash ? money(cash) : "", ariaLabel: t("Cash received") });
    const check = () => button.disabled = !cart.length || cash < s.total || !$("warehouse").value || !$("account").value;
    input.oninput = () => { cash = Number(input.value.replace(/\D/g, "")); input.value = cash ? money(cash) : ""; check(); };
    input.onkeydown = e => { if (e.key === "Enter" && !button.disabled) pay(); };
    const quick = s.total ? [...new Set([s.total, ...[50e3, 100e3, 500e3].map(x => Math.ceil(s.total / x) * x)])] : [];
    box.replaceChildren(...cart.map(l => el("div", { className: "row" }, el("span", { textContent: l.item.name }), el("button", { type: "button", textContent: "−", ariaLabel: t("Less"), onclick: () => change(l, -1) }), el("b", { textContent: l.qty }), el("button", { type: "button", textContent: "+", ariaLabel: t("More"), onclick: () => change(l, 1) }), el("strong", { textContent: money(lineNet(l)) }))),
      cart.length ? "" : el("p", { className: "quiet", textContent: t("Choose items to start the sale.") }),
      el("dl", {}, el("dt", { textContent: t("Subtotal") }), el("dd", { textContent: money(s.net) }), el("dt", { textContent: t("Tax") }), el("dd", { textContent: money(s.tax) }), el("dt", { textContent: t("Total") }), el("dd", { className: "grand", textContent: money(s.total) })),
      el("label", { className: "quiet", htmlFor: "cash", textContent: t("Cash received") }), input, el("div", { className: "quick" }, ...quick.map(x => el("button", { type: "button", textContent: money(x), onclick: () => { cash = x; input.value = money(x); check(); } }))), button);
    check();
  }
  function drawQueue() {
    const all = sales().reverse();
    $("queue").replaceChildren(el("header", {}, el("h2", { textContent: t("Sales on this device") }), el("span", { className: "grow" }), el("button", { type: "button", textContent: t("Close"), onclick: () => $("queue").close() })), all.length ? "" : el("p", { className: "quiet", textContent: t("Nothing is waiting.") }),
      ...all.map(s => el("div", { className: "sale" }, el("b", { textContent: `${new Date(s.at).toLocaleString(catalog.language)} · ${s.lines.map(l => `${l.qty} × ${l.name}`).join(", ")}` }), el("strong", { textContent: money(s.total) }), el("span", { className: s.sent ? "sent" : "quiet", textContent: s.sent ? `${t("Sent")} · ${s.number}` : t(s.error ? "Refused by the server" : "Waiting to be sent") }), s.error && !s.sent ? el("span", { className: "why", textContent: s.error }) : null,
        el("span", { className: "acts" }, el("button", { type: "button", textContent: t("Print receipt"), onclick: () => print(s) }), ...(s.error && !s.sent ? [el("button", { type: "button", textContent: t("Try again"), onclick: () => { delete s.error; write(PRE + s.key, s); send().then(drawQueue); } }), el("button", { type: "button", textContent: t("Delete"), onclick: () => { if (confirm(t("Delete this sale? It was paid but is not in the books."))) { store.removeItem(PRE + s.key); draw(); drawQueue(); } } })] : [])))));
  }
  function choose(id, list) { const box = $(id), now = store.getItem("till." + id); box.replaceChildren(...list.map(x => el("option", { value: x.id, textContent: x.name }))); if (list.some(x => x.id === now)) box.value = now; box.onchange = () => { store.setItem("till." + id, box.value); drawCart(); }; }
  function draw() {
    const n = open().length, notice = $("notice"), link = () => el("a", { href: "/login?returnUrl=%2Ftill%2Findex.html", textContent: t("Sign in") });
    $("net").textContent = online ? t("Online") : t("Offline. Sales are kept on this device and sent later."); $("net").className = online ? "" : "off";
    $("queue-open").textContent = `${t("Waiting to be sent")}: ${n}`; $("queue-open").className = n ? "has" : ""; $("refresh").textContent = t("Update items and prices"); $("back").textContent = t("Back to Bagus ERP");
    notice.hidden = !(signedOut || !catalog);
    if (signedOut) notice.replaceChildren(`${catalog ? t("Sign in again to send the sales that are waiting.") : ""} `, link()); else if (!catalog) notice.replaceChildren(t("Open this page once with a connection to load items and prices."));
    $("app").hidden = !catalog; if (!catalog) return;
    document.documentElement.lang = catalog.language; document.title = `${t("Point of sale")} · Bagus ERP`; $("company").textContent = catalog.company; $("search").placeholder = $("search").ariaLabel = t("Scan a barcode or type a name"); $("wh-label").textContent = t("Warehouse"); $("ac-label").textContent = t("Cash account");
    choose("warehouse", catalog.warehouses); choose("account", catalog.accounts); drawTiles(); if (document.activeElement?.id !== "cash") drawCart();
  }

  $("search").oninput = drawTiles;
  $("search").onkeydown = e => { if (e.key !== "Enter") return; const q = e.target.value.trim().toLowerCase(), hit = catalog.items.find(i => i.barcode === q || i.code.toLowerCase() === q) ?? ($("tiles").querySelectorAll("button").length === 1 ? catalog.items.find(i => i.name.toLowerCase().includes(q) || i.code.toLowerCase().includes(q)) : null); if (hit) { add(hit); e.target.value = ""; drawTiles(); } };
  $("queue-open").onclick = () => { drawQueue(); $("queue").showModal(); };
  $("refresh").onclick = async () => { if (await load()) { $("refresh").textContent = t("Items updated"); send(); } };
  addEventListener("online", send); addEventListener("offline", () => { online = false; draw(); });
  setInterval(() => { if (open().some(s => !s.error) || !online) (online || navigator.onLine) && (open().some(s => !s.error) ? send() : load()); }, 20000);
  navigator.storage?.persist?.();
  if ("serviceWorker" in navigator) navigator.serviceWorker.register("sw.js");
  draw(); load().then(send);
})();
