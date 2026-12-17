// Counting stock with a scanner or a phone. A hardware scanner types the code and Enter; the camera works where the browser has BarcodeDetector.
// The count is kept on the device until it is saved as a draft stock count, which someone reviews and posts.
(() => {
  const $ = id => document.getElementById(id), KEY = "scan.count";
  let catalog = null, counted = JSON.parse(localStorage.getItem(KEY) || "{}"), stream = null;
  const t = s => catalog?.texts[s] ?? s, keep = () => localStorage.setItem(KEY, JSON.stringify(counted));
  const el = (tag, o = {}, ...kids) => { const e = Object.assign(document.createElement(tag), o); e.append(...kids.filter(k => k != null)); return e; };

  async function load() {
    const r = await fetch("/api/v1/inventory/scan-catalog", { credentials: "same-origin", redirect: "manual" }).catch(() => null);
    if (!r || !r.ok) { notice(t("Sign in")); return; }
    catalog = await r.json();
    catalog.byCode = new Map(catalog.codes.map(c => [c.code.toUpperCase(), c]));
    catalog.byId = new Map(catalog.items.map(i => [i.id, i]));
    draw();
  }
  function notice(text) { const n = $("notice"); n.hidden = false; n.replaceChildren(text, " ", el("a", { href: "/login?returnUrl=%2Fscan%2Findex.html", textContent: t("Sign in") })); }

  function scan(raw) {
    const code = raw.trim().toUpperCase(); if (!code) return;
    const hit = catalog.byCode.get(code), last = $("last");
    if (!hit) { last.textContent = `${t("Unknown barcode")}: ${raw}`; last.className = "bad"; navigator.vibrate?.(200); return; }
    counted[hit.itemId] = (counted[hit.itemId] ?? 0) + hit.factor; keep();
    const item = catalog.byId.get(hit.itemId); last.textContent = `${item.code} ${item.name} +${hit.factor} = ${counted[hit.itemId]}`; last.className = "";
    drawList();
  }

  function drawList() {
    const ids = Object.keys(counted);
    $("list").replaceChildren(...ids.map(id => {
      const item = catalog.byId.get(id); if (!item) return null;
      const box = el("input", { type: "number", min: "0", step: "any", value: counted[id], ariaLabel: item.name });
      box.onchange = () => { counted[id] = Number(box.value) || 0; keep(); };
      return el("li", {}, el("span", {}, el("b", { textContent: item.name }), el("br"), el("small", { textContent: `${item.code} · ${item.uom}` })), box, el("button", { type: "button", textContent: "×", ariaLabel: t("Remove"), onclick: () => { delete counted[id]; keep(); drawList(); } }));
    }));
    if (!ids.length) $("list").append(el("li", { className: "quiet", textContent: t("Nothing scanned yet.") }));
    $("save").disabled = !ids.length || !$("warehouse").value;
  }

  async function save() {
    const lines = Object.entries(counted).map(([itemId, qty]) => ({ itemId, countedQty: qty }));
    const r = await fetch("/api/v1/stock-counts", { method: "POST", credentials: "same-origin", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ warehouseId: $("warehouse").value, lines }) }).catch(() => null);
    if (!r) return;
    if (r.status === 401) { notice(t("Sign in again to save.")); return; }
    const body = await r.json().catch(() => ({}));
    if (!r.ok) { $("last").textContent = body.detail || body.title || `HTTP ${r.status}`; $("last").className = "bad"; return; }
    counted = {}; keep(); drawList(); $("last").textContent = t("Saved as {0}. It waits as a draft for review.").replace("{0}", body.docNo); $("last").className = "";
  }

  async function camera() {
    if (stream) { stream.getTracks().forEach(x => x.stop()); stream = null; $("video").hidden = true; return; }
    const detector = new BarcodeDetector();
    stream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: "environment" } }).catch(() => null);
    if (!stream) return;
    const v = $("video"); v.srcObject = stream; v.hidden = false; await v.play();
    let last = "", at = 0;
    const look = async () => {
      if (!stream) return;
      for (const b of await detector.detect(v).catch(() => [])) if (b.rawValue !== last || Date.now() - at > 1500) { last = b.rawValue; at = Date.now(); scan(b.rawValue); }
      requestAnimationFrame(look);
    };
    look();
  }

  function draw() {
    document.documentElement.lang = catalog.language; document.title = `${t("Count stock")} · Bagus ERP`;
    $("title").textContent = t("Count stock"); $("back").textContent = t("Back to Bagus ERP"); $("wh-label").textContent = t("Warehouse");
    $("code").placeholder = $("code").ariaLabel = t("Scan a barcode or type a code"); $("save").textContent = t("Save as stock count"); $("clear").textContent = t("Clear");
    const wh = $("warehouse"); wh.replaceChildren(...catalog.warehouses.map(w => el("option", { value: w.id, textContent: w.name }))); wh.value = localStorage.getItem("scan.warehouse") ?? wh.value;
    wh.onchange = () => { localStorage.setItem("scan.warehouse", wh.value); drawList(); };
    if ("BarcodeDetector" in window) { $("camera").hidden = false; $("camera").textContent = t("Use the camera"); }
    $("app").hidden = false; drawList();
  }

  $("code").onkeydown = e => { if (e.key === "Enter") { scan(e.target.value); e.target.value = ""; } };
  $("camera").onclick = camera;
  $("clear").onclick = () => { counted = {}; keep(); drawList(); };
  $("save").onclick = save;
  load();
})();
