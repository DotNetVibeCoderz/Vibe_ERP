// Visual workflow designer of Bagus ERP. One module without dependencies for the web app, the VS Code extension and `bagus workflow design`.
// mount(root, { workflow, catalog, texts, readOnly, onChange }) edits a workflow in the same shape as a *.workflow.json file.

const W = 220, H = 64, GRID = 10;

// ---- the kinds of steps
const f = (key, label, type = "text", more = {}) => ({ key, label, type, ...more });
const REPORT = [f("report", "Report", "report"), f("period", "Period", "choice", { options: ["", "Yesterday", "LastWeek", "LastMonth", "MonthToDate", "YearToDate"] }), f("format", "Format", "choice", { options: ["", "Pdf", "Xlsx", "Csv"] })];
const KINDS = {
    If: { group: "Flow", title: "If", hint: "Yes or no, by a condition", icon: "M8 2L14 8L8 14L2 8Z", fields: [f("condition", "Condition", "expr")] },
    Switch: { group: "Flow", title: "Choose a path", hint: "One way out per value", icon: "M8 2V6M8 6L3 13M8 6V13M8 6L13 13", fields: [f("value", "Value to compare", "expr", { hint: "{status}" }), f("cases", "Cases", "list")] },
    Parallel: { group: "Flow", title: "Side by side", hint: "Several branches at the same time", icon: "M8 2V5M3 5H13M3 5V13M8 5V13M13 5V13", fields: [] },
    Join: { group: "Flow", title: "Bring together", hint: "Waits for all branches that are under way", icon: "M3 3V10M13 3V10M8 3V14M3 10H13", fields: [] },
    ForEach: { group: "Flow", title: "For each", hint: "Repeats a branch for every line or record", icon: "M13 8A5 5 0 1 1 11 4M11 1V4.5H7.5", fields: [f("$target", "List", "list-name", { hint: "lines" })] },
    Wait: { group: "Flow", title: "Wait", hint: "For a period, until a date or for an event", icon: "M8 2A6 6 0 1 0 8.01 2M8 4.5V8L10.5 10", fields: [f("for", "For a period", "text", { hint: "3 days" }), f("until", "Until a date", "text", { hint: "=adddays(dueDate, -3)" }), f("event", "Event", "event"), f("match", "Only when", "text", { hint: "id={id}" })] },
    Stop: { group: "Flow", title: "Stop", hint: "Ends the whole workflow", icon: "M4 4H12V12H4Z", fields: [f("$values", "Result for the calling workflow", "values")] },
    Task: { group: "People", title: "Ask someone", hint: "A task with choices, a form, reminders and escalation", icon: "M8 8A3 3 0 1 0 7.99 8M2.5 14C3 10.5 13 10.5 13.5 14", fields: [f("$target", "Who", "people"), f("title", "Title", "text"), f("text", "Explanation", "area"), f("choices", "Choices", "list", { hint: "Approve, Reject" }), f("mode", "Answer needed from", "choice", { options: ["one", "all"] }), f("within", "Time to answer", "text", { hint: "3 days" }), f("remind", "Remind every", "text", { hint: "1 days" }), f("escalateTo", "When late, also ask", "people"), f("form", "Questions", "form")] },
    Notify: { group: "People", title: "Notify", hint: "A message in the ERP, and by email if the person wants that", icon: "M4 11V7A4 4 0 0 1 12 7V11L13.5 12.5H2.5ZM6.5 14H9.5", fields: [f("$target", "Who", "people"), f("title", "Message", "text"), f("href", "Page to open", "text", { hint: "/dashboards/sales" })] },
    Email: { group: "People", title: "Send email", hint: "To any address, with a report if you like", icon: "M2 4H14V12H2ZM2 4L8 9L14 4", fields: [f("$target", "To", "text", { hint: "{email}" }), f("subject", "Subject"), f("body", "Text", "area"), f("document", "Attach the document as PDF", "choice", { options: ["", "yes"] }), ...REPORT] },
    Find: { group: "Records", title: "Find records", hint: "A list for a loop, or the first match", icon: "M7 2A5 5 0 1 0 7.01 2M10.8 10.8L14 14", fields: [f("$target", "Type", "type"), f("filter", "Filter", "text", { hint: "status=Posted; total=>1000000" }), f("sort", "Sort by", "text", { hint: "-date" }), f("take", "At most", "text", { hint: "100" })] },
    Create: { group: "Records", title: "Create record", hint: "A document or other record", icon: "M4 2H9.5L12.5 5V14H4ZM8 7V12M5.5 9.5H10.5", fields: [f("$target", "Type", "type", { can: "create" }), f("$values", "Values", "values", { of: "target" })] },
    Update: { group: "Records", title: "Change record", hint: "This record, or another by its id", icon: "M3 13L4 9.5L11 2.5L13.5 5L6.5 12Z", fields: [f("$target", "Type (empty: this record)", "type", { can: "update" }), f("$values", "Values", "values", { of: "target", id: true })] },
    Act: { group: "Records", title: "Submit, post or cancel", hint: "Approving stays with people", icon: "M3 8.5L6.5 12L13 4.5", fields: [f("action", "Action", "choice", { options: ["submit", "post", "cancel"] }), f("$target", "Type (empty: this record)", "type", { document: true }), f("id", "Id (empty: this record)"), f("reason", "Reason")] },
    Convert: { group: "Records", title: "Make next document", hint: "Such as an invoice from a delivery", icon: "M2 4H8V10H2ZM8 7H13M10.5 4.5L13 7L10.5 9.5M8 13H14", fields: [f("$target", "Into", "type", { converts: true })] },
    Comment: { group: "Records", title: "Add comment", hint: "On this record", icon: "M2.5 3H13.5V11H7L4 13.8V11H2.5Z", fields: [f("text", "Text", "area")] },
    Attach: { group: "Records", title: "Attach report", hint: "Saves a report with this record", icon: "M11.5 6L6.5 11A2 2 0 0 1 3.7 8.2L9 3A3 3 0 0 1 13.2 7.2L8 12.5", fields: REPORT },
    Function: { group: "Systems", title: "Call function", hint: "Business logic of a module or plugin", icon: "M6 3C4 3 4.5 7 2.5 8C4.5 9 4 13 6 13M10 3C12 3 11.5 7 13.5 8C11.5 9 12 13 10 13", fields: [f("$target", "Function", "function"), f("$values", "Input", "values", { of: "function" })] },
    Http: { group: "Systems", title: "Call web service", hint: "Through a connection set up by an administrator", icon: "M8 2A6 6 0 1 0 8.01 2M2 8H14M8 2C5 5 5 11 8 14C11 11 11 5 8 2", fields: [f("$target", "Connection", "connection"), f("method", "Method", "choice", { options: ["GET", "POST", "PUT", "PATCH", "DELETE"] }), f("path", "Path", "text", { hint: "v1/orders/{docNo}" }), f("query", "Query", "object"), f("body", "Body", "json")] },
    Workflow: { group: "Systems", title: "Run workflow", hint: "Another workflow that starts by hand", icon: "M2.5 2.5H7V6H2.5ZM9 10H13.5V13.5H9ZM4.7 6V11.7H9", fields: [f("$target", "Workflow", "workflow"), f("wait", "Wait until it has ended", "choice", { options: ["", "false"], names: { "": "Yes", false: "No" } }), f("$values", "Input", "values", { except: ["wait"] })] },
    Event: { group: "Systems", title: "Publish event", hint: "For webhooks and other workflows", icon: "M8 8H8.01M5 11A4.2 4.2 0 0 1 5 5M11 5A4.2 4.2 0 0 1 11 11M2.8 13A7.2 7.2 0 0 1 2.8 3M13.2 3A7.2 7.2 0 0 1 13.2 13", fields: [f("$target", "Event name", "text", { hint: "order-late" }), f("$values", "Content", "values")] },
    Set: { group: "Systems", title: "Set values", hint: "Calculate and keep for later steps", icon: "M3 6H13M3 10H13", fields: [f("$values", "Values", "values")] },
};
const GROUPS = ["Flow", "People", "Records", "Systems"];
const PORTS = { next: "then", yes: "yes", no: "no", other: "otherwise", each: "for each", done: "afterwards", expired: "too late", error: "on error" };
const START_ICON = "M4.5 2.8L13 8L4.5 13.2Z";
const canFail = k => !["If", "Switch", "Parallel", "Join", "ForEach", "Wait", "Stop"].includes(k);
const list = v => Array.isArray(v) ? v.map(String) : String(v ?? "").split(",").map(s => s.trim()).filter(Boolean);

export function ports(n) {
    const i = n.input ?? {};
    switch (n.kind) {
        case "If": return ["yes", "no"];
        case "Switch": return [...new Set(list(i.cases)), "other"];
        case "ForEach": return ["each", "done"];
        case "Task": return [...new Set(list(i.choices).length ? list(i.choices) : ["Done"]), "expired"];
        case "Wait": return i.event ? ["next", "expired"] : ["next"];
        case "Stop": return [];
        default: return ["next"];
    }
}

/** Any form of steps to { nodes, links, form }. A plain list becomes one line. */
export function toDesign(steps) {
    if (typeof steps === "string") { try { steps = JSON.parse(steps || "[]"); } catch { steps = []; } }
    if (Array.isArray(steps)) {
        const nodes = steps.map((s, i) => ({ ...s, id: s.id ?? "s" + (i + 1), x: 0, y: 120 * (i + 1) }));
        return { nodes, links: nodes.map((n, i) => ({ from: i ? nodes[i - 1].id : "start", to: n.id, port: "next" })), form: [] };
    }
    return { nodes: (steps?.nodes ?? []).map(n => ({ x: 0, y: 0, ...n })), links: (steps?.links ?? []).map(l => ({ port: "next", ...l })), form: steps?.form ?? [] };
}

/** Places the steps in layers below the start. Returns new positions by id. */
export function arrange(design) {
    const out = id => design.links.filter(l => l.from === id).map(l => l.to);
    const rank = { start: 0 }, state = {};
    const order = [];
    const visit = id => { if (state[id]) return; state[id] = 1; for (const t of out(id)) visit(t); state[id] = 2; order.unshift(id); };
    visit("start"); for (const n of design.nodes) visit(n.id);
    const place = Object.fromEntries(order.map((id, i) => [id, i]));
    for (const id of order) { rank[id] ??= 1; for (const t of out(id)) if (place[t] > place[id]) rank[t] = Math.max(rank[t] ?? 1, rank[id] + 1); }
    const layers = [];
    for (const id of order) (layers[rank[id]] ??= []).push(id);
    const x = { start: 0 }, result = {};
    for (const layer of layers.filter(Boolean)) {
        const wish = id => { const p = design.links.filter(l => l.to === id && x[l.from] !== undefined && place[l.from] < place[id]).map(l => { const src = design.nodes.find(n => n.id === l.from), ps = src ? [...ports(src), "error"] : ["next"]; return x[l.from] + (ps.indexOf(l.port) - (ports(src ?? { kind: "Set" }).length - 1) / 2) * (W + 40); }); return p.length ? p.reduce((a, b) => a + b, 0) / p.length : 0; };
        const wanted = layer.map(id => ({ id, at: id === "start" ? 0 : wish(id) })).sort((a, b) => a.at - b.at);
        for (let i = 1; i < wanted.length; i++) wanted[i].at = Math.max(wanted[i].at, wanted[i - 1].at + W + 40);
        const shift = wanted.length > 1 ? (wanted.reduce((s, w) => s + w.at, 0) - layer.map(id => id === "start" ? 0 : wish(id)).reduce((a, b) => a + b, 0)) / wanted.length : 0;
        for (const w of wanted) { x[w.id] = w.at - shift; result[w.id] = { x: Math.round((w.at - shift) / GRID) * GRID, y: rank[w.id] * 130 }; }
    }
    return result;
}

const el = (tag, props = {}, ...children) => {
    const e = document.createElement(tag);
    for (const [k, v] of Object.entries(props)) {
        if (v === undefined || v === null || v === false) continue;
        if (k.startsWith("on")) e.addEventListener(k.slice(2), v); else if (k === "class") e.className = v; else if (k in e && typeof v !== "string") e[k] = v; else e.setAttribute(k, v === true ? "" : v);
    }
    e.append(...children.flat().filter(c => c !== null && c !== undefined && c !== false));
    return e;
};
const icon = d => { const s = document.createElementNS("http://www.w3.org/2000/svg", "svg"); s.setAttribute("viewBox", "0 0 16 16"); s.setAttribute("class", "wf-icon"); s.setAttribute("aria-hidden", "true"); const p = document.createElementNS(s.namespaceURI, "path"); p.setAttribute("d", d); s.append(p); return s; };
const svg = (tag, props) => { const e = document.createElementNS("http://www.w3.org/2000/svg", tag); for (const [k, v] of Object.entries(props)) e.setAttribute(k, v); return e; };
let serial = 0;

export function mount(root, options) {
    const t = (s, ...a) => (options.texts?.[s] ?? s).replace(/\{(\d)\}/g, (m, i) => a[i] ?? m);
    const uid = "wf" + ++serial;
    const catalog = { types: [], functions: [], events: [], roles: [], users: [], reports: [], connections: [], workflows: [], ...options.catalog };
    const readOnly = !!options.readOnly;
    let wf, design, selection = new Set(["start"]), link = null, issues = [], run = null, tab = "step", view = { x: 0, y: 0, k: 1 }, undo = [], redo = [], clip = null, lastInput = null, quiet = false, changeTimer = 0;

    root.classList.add("wf"); root.replaceChildren();
    const world = el("div", { class: "wf-world" }), wires = svg("svg", { class: "wf-wires" }), canvas = el("div", { class: "wf-canvas", tabindex: "0", role: "application", "aria-label": t("Workflow canvas") }, world);
    const palette = el("aside", { class: "wf-palette", "aria-label": t("Steps") }), inspector = el("aside", { class: "wf-inspector", "aria-label": t("Properties") }), bar = el("div", { class: "wf-bar", role: "toolbar" }), menu = el("div", { class: "wf-menu", hidden: true });
    world.append(wires);
    root.append(palette, el("div", { class: "wf-middle" }, bar, canvas), inspector, menu);

    // ---- state
    const start = () => ({ id: "start", kind: "Start", x: 0, y: 0, ...(design.start ?? {}) });
    const node = id => id === "start" ? start() : design.nodes.find(n => n.id === id);
    const snapshot = () => JSON.stringify({ wf: { ...wf, steps: undefined }, design });
    const value = () => ({ ...wf, steps: { nodes: design.nodes, links: design.links, ...(design.form?.length ? { form: design.form } : {}) } });
    const changed = () => { if (quiet) return; clearTimeout(changeTimer); changeTimer = setTimeout(() => options.onChange?.(value()), 150); };
    let before = null;
    /** Makes one step for undo. Typing in the same field counts as one change. */
    function edit(change, key = null) {
        if (readOnly) return;
        if (key === null || key !== before) undo.push(snapshot());
        if (undo.length > 200) undo.shift();
        before = key; redo = [];
        change(); changed();
    }
    function restore(from, to) { if (!from.length || readOnly) return; to.push(snapshot()); const s = JSON.parse(from.pop()); wf = s.wf; design = s.design; before = null; selection = new Set([...selection].filter(id => node(id))); render(); changed(); }

    function setWorkflow(w, keep = false) {
        wf = { name: "", trigger: "Event", eventPattern: "", frequency: "Daily", day: 1, hour: 7, active: true, ...w }; design = toDesign(w.steps); delete wf.steps;
        if (design.nodes.length && design.nodes.every(n => !n.x && !n.y)) place();
        if (!keep) { undo = []; redo = []; selection = new Set(["start"]); link = null; }
        render(); if (!keep) requestAnimationFrame(fit);
    }
    const place = () => { const p = arrange(design); for (const n of design.nodes) Object.assign(n, p[n.id]); };

    // ---- canvas
    const box = id => { const n = node(id); return { x: n.x, y: n.y, w: W, h: H }; };
    const portAt = (n, p) => { const all = outs(n), i = all.indexOf(p); return { x: n.x + W * (i + 1) / (all.length + 1), y: n.y + H }; };
    /** Ways out that are drawn: the error way only when it is used or the step is selected. */
    const outs = n => n.kind === "Start" ? ["next"] : [...ports(n), ...(canFail(n.kind) && (selection.has(n.id) || design.links.some(l => l.from === n.id && l.port === "error")) ? ["error"] : [])];
    const portName = p => t(PORTS[p] ?? p);
    const curve = (a, b) => { const d = Math.max(30, Math.abs(b.y - a.y) / 2); return b.y > a.y + 10 ? `M${a.x} ${a.y}C${a.x} ${a.y + d} ${b.x} ${b.y - d} ${b.x} ${b.y}` : `M${a.x} ${a.y}C${a.x} ${a.y + 70} ${a.x + W} ${a.y + 70} ${(a.x + b.x) / 2 + W} ${(a.y + b.y) / 2}S${b.x} ${b.y - 70} ${b.x} ${b.y}`; };
    const title = n => n.kind === "Start" ? t("Start") : n.note || t(KINDS[n.kind]?.title ?? n.kind);
    const nameOf = (all, key, v) => all.find(x => x[key] === v)?.title ?? all.find(x => x[key] === v)?.name ?? v;
    function summary(n) {
        const i = n.input ?? {};
        if (n.kind === "Start") return wf.trigger === "Event" ? wf.eventPattern || t("Choose an event") : wf.trigger === "Schedule" ? `${t(wf.frequency)}, ${String(wf.hour).padStart(2, "0")}:00` : wf.trigger === "Manual" ? t("By hand") : "Webhook";
        switch (n.kind) {
            case "If": return i.condition ?? "";
            case "Switch": return i.value ?? "";
            case "Wait": return i.event || i.until || i.for || "";
            case "Set": return Object.keys(i).join(", ");
            case "Function": return nameOf(catalog.functions, "key", n.target);
            case "Create": case "Find": case "Convert": return nameOf(catalog.types, "key", n.target);
            case "Update": return n.target ? nameOf(catalog.types, "key", n.target) : Object.keys(i).join(", ");
            case "Act": return t(i.action ?? "");
            case "Http": return [i.method ?? "GET", nameOf(catalog.connections, "code", n.target), i.path].filter(Boolean).join(" ");
            case "Comment": return i.text ?? "";
            case "Attach": return nameOf(catalog.reports, "key", i.report);
            case "Workflow": return nameOf(catalog.workflows, "code", n.target);
            default: return n.target ?? "";
        }
    }
    const runsOf = id => run?.log.filter(l => l.node === id) ?? [];
    const times = id => runsOf(id).filter(l => l.port || l.failed).length;
    const runState = id => { if (!run) return ""; if (id === "start") return "ok"; if (run.waiting?.includes(id)) return "waiting"; const r = runsOf(id); return !r.length ? "idle" : r.at(-1).failed ? "failed" : r.at(-1).result === "skipped" ? "skipped" : "ok"; };

    function renderCanvas() {
        world.style.transform = `translate(${view.x}px,${view.y}px) scale(${view.k})`;
        canvas.style.backgroundSize = `${20 * view.k}px ${20 * view.k}px`; canvas.style.backgroundPosition = `${view.x}px ${view.y}px`;
        for (const e of [...world.querySelectorAll(".wf-node")]) e.remove();
        const focus = document.activeElement?.dataset?.node;
        for (const n of [start(), ...design.nodes]) {
            const k = KINDS[n.kind], bad = issues.filter(i => i.node === n.id), state = runState(n.id);
            const e = el("div", { class: `wf-node g-${(k?.group ?? "Start").toLowerCase()} ${selection.has(n.id) ? "selected" : ""} ${bad.length ? "bad" : ""} ${state ? "run-" + state : ""}`, tabindex: "0", role: "button", "data-node": n.id, "aria-pressed": String(selection.has(n.id)), "aria-label": `${title(n)} ${summary(n)}`, title: bad.map(b => t(b.message)).join("\n") || undefined },
                el("span", { class: "wf-badge" }, icon(k?.icon ?? START_ICON)), el("span", { class: "wf-words" }, el("b", {}, title(n)), el("small", {}, summary(n) || (bad.length ? t(bad[0].message) : ""))),
                times(n.id) > 1 && el("span", { class: "wf-count" }, times(n.id) + "×"));
            e.style.left = n.x + "px"; e.style.top = n.y + "px";
            const all = outs(n);
            for (const p of all) {
                if (readOnly && !design.links.some(l => l.from === n.id && l.port === p)) continue;
                const used = design.links.some(l => l.from === n.id && l.port === p);
                const b = el("button", { class: `wf-port ${used ? "used" : ""} ${p === "error" ? "error" : ""}`, type: "button", tabindex: "-1", "data-port": p, "aria-label": t("Add step after {0}", portName(p)), title: used ? portName(p) : t("Click to add a step, or drag to another step") }, used ? "" : "+");
                b.style.left = `${100 * (all.indexOf(p) + 1) / (all.length + 1)}%`;
                e.append(b);
                if (all.length > 1) { const s = el("span", { class: "wf-port-name" }, portName(p)); s.style.left = b.style.left; s.style.maxWidth = `${Math.max(60, W / all.length)}px`; e.append(s); }
            }
            world.append(e);
            if (focus === n.id) e.focus({ preventScroll: true });
        }
        wires.replaceChildren(...design.links.flatMap(l => {
            const a = node(l.from), b = node(l.to); if (!a || !b) return [];
            const d = curve(portAt(a, l.port), { x: b.x + W / 2, y: b.y - 2 });
            const taken = run && runsOf(l.to).length && (l.from === "start" || runsOf(l.from).some(r => (r.port ?? "next") === l.port || a.kind === "ForEach" || a.kind === "Join"));
            const c = `wf-wire ${link && link.from === l.from && link.to === l.to && link.port === l.port ? "selected" : ""} ${l.port === "error" ? "error" : ""} ${taken ? "taken" : ""}`;
            const hit = svg("path", { d, class: "wf-hit" }); hit.addEventListener("pointerdown", ev => { ev.stopPropagation(); link = l; selection.clear(); canvas.focus(); render(); });
            return [svg("path", { d, class: c }), hit];
        }));
    }

    function fit() {
        const all = [start(), ...design.nodes], r = canvas.getBoundingClientRect(); if (!r.width) return;
        const [x1, y1, x2, y2] = [Math.min(...all.map(n => n.x)), Math.min(...all.map(n => n.y)), Math.max(...all.map(n => n.x)) + W, Math.max(...all.map(n => n.y)) + H + 40];
        view.k = Math.min(1, Math.max(.25, Math.min((r.width - 60) / (x2 - x1), (r.height - 60) / (y2 - y1))));
        view.x = (r.width - (x2 - x1) * view.k) / 2 - x1 * view.k; view.y = Math.max(30, (r.height - (y2 - y1) * view.k) / 2) - y1 * view.k;
        renderCanvas();
    }
    function zoom(by, at) { const r = canvas.getBoundingClientRect(), p = at ?? { x: r.width / 2, y: r.height / 2 }, k = Math.min(2, Math.max(.25, view.k * by)); view.x = p.x - (p.x - view.x) * k / view.k; view.y = p.y - (p.y - view.y) * k / view.k; view.k = k; renderCanvas(); }
    const point = ev => { const r = canvas.getBoundingClientRect(); return { x: (ev.clientX - r.left - view.x) / view.k, y: (ev.clientY - r.top - view.y) / view.k }; };
    const snap = v => Math.round(v / GRID) * GRID;

    // ---- changes
    const newId = () => { let i = design.nodes.length + 1; while (node("s" + i)) i++; return "s" + i; };
    function add(kind, at, from, port = "next", more = {}) {
        let n;
        edit(() => {
            n = { id: newId(), kind, target: "", input: {}, x: snap(at.x), y: snap(at.y), ...more };
            if (kind === "Task" && !n.input.choices) n.input.choices = [t("Approve"), t("Reject")];
            if (kind === "Act" && !n.input.action) n.input.action = "submit";
            design.nodes.push(n);
            if (from) {
                const old = design.links.filter(l => l.from === from && l.port === port);
                if (old.length && node(from).kind !== "Parallel" && ports(n).length) { for (const l of old) l.from = n.id, l.port = ports(n)[0]; for (const m of design.nodes) if (m !== n && m.y >= n.y) m.y += 130; } // put in between
                design.links.push({ from, to: n.id, port });
            }
        });
        selection = new Set([n.id]); link = null; tab = "step"; render(); reveal(n.id); return n;
    }
    /** Adds after a step at its free way out, or in between when there is none. */
    function addAfter(kind, id, port) {
        const n = node(id), all = outs(n).filter(p => p !== "error"); port ??= all.find(p => !design.links.some(l => l.from === id && l.port === p)) ?? all[0];
        if (!port) return add(kind, { x: n.x + W + 40, y: n.y });
        const i = all.indexOf(port), many = node(id).kind === "Parallel" ? design.links.filter(l => l.from === id).length : 0;
        return add(kind, { x: n.x + (all.length > 1 && i >= 0 ? (i - (all.length - 1) / 2) * (W + 40) : many * (W + 40)), y: n.y + 130 }, id, port);
    }
    function connect(from, port, to) {
        if (from === to || design.links.some(l => l.from === from && l.port === port && l.to === to)) return;
        edit(() => { if (node(from).kind !== "Parallel") design.links = design.links.filter(l => !(l.from === from && l.port === port)); design.links.push({ from, to, port }); }); render();
    }
    function remove() {
        if (link) { edit(() => { design.links = design.links.filter(l => l !== link); }); link = null; render(); return; }
        const ids = [...selection].filter(id => id !== "start"); if (!ids.length) return;
        edit(() => {
            for (const id of ids) { // close the gap when a step has one way in and one way on
                const ins = design.links.filter(l => l.to === id), on = design.links.filter(l => l.from === id);
                design.links = design.links.filter(l => l.to !== id && l.from !== id);
                if (on.length === 1 && !ids.includes(on[0].to)) for (const l of ins) if (!ids.includes(l.from)) design.links.push({ ...l, to: on[0].to });
            }
            design.nodes = design.nodes.filter(n => !ids.includes(n.id));
        });
        selection = new Set(["start"]); render();
    }
    function copy() { const ids = [...selection].filter(id => id !== "start"); if (ids.length) clip = JSON.stringify({ nodes: design.nodes.filter(n => ids.includes(n.id)), links: design.links.filter(l => ids.includes(l.from) && ids.includes(l.to)) }); }
    function paste() {
        if (!clip) return; const c = JSON.parse(clip), map = {};
        edit(() => { for (const n of c.nodes) { const id = newId(); map[n.id] = id; design.nodes.push({ ...n, id, name: undefined, x: n.x + 30, y: n.y + 30 }); } for (const l of c.links) design.links.push({ ...l, from: map[l.from], to: map[l.to] }); });
        selection = new Set(Object.values(map)); render();
    }
    function reveal(id) { const b = box(id), r = canvas.getBoundingClientRect(), x = b.x * view.k + view.x, y = b.y * view.k + view.y; if (x < 10) view.x += 30 - x; if (y < 10) view.y += 30 - y; if (x + W * view.k > r.width) view.x -= x + W * view.k - r.width + 30; if (y + (H + 50) * view.k > r.height) view.y -= y + (H + 50) * view.k - r.height + 30; renderCanvas(); }

    function pick(x, y, choose) {
        const search = el("input", { type: "search", placeholder: t("Search steps"), "aria-label": t("Search steps") }), box = el("div", { class: "wf-menu-list" });
        const close = () => { menu.hidden = true; document.removeEventListener("pointerdown", outside, true); };
        const outside = e => { if (!menu.contains(e.target)) close(); };
        const fill = () => box.replaceChildren(...kindButtons(search.value, k => { close(); choose(k); }));
        search.addEventListener("input", fill); fill(); menu.replaceChildren(search, box); menu.hidden = false;
        const r = root.getBoundingClientRect(); menu.style.left = Math.max(4, Math.min(x - r.left, r.width - 290)) + "px"; menu.style.top = Math.max(4, Math.min(y - r.top, r.height - 370)) + "px";
        menu.onkeydown = e => { if (e.key === "Escape") { close(); canvas.focus(); } else if (e.key === "Enter" && e.target === search) box.querySelector("button")?.click(); };
        document.addEventListener("pointerdown", outside, true); search.focus();
    }
    function kindButtons(filter, choose) {
        const q = (filter ?? "").trim().toLowerCase();
        return GROUPS.flatMap(g => { const hits = Object.entries(KINDS).filter(([k, v]) => v.group === g && (!q || (t(v.title) + " " + t(v.hint) + " " + k).toLowerCase().includes(q))); return hits.length ? [el("h4", {}, t(g)), ...hits.map(([k, v]) => { const b = el("button", { type: "button", class: "wf-kind g-" + g.toLowerCase(), title: t(v.hint), draggable: "true", "data-kind": k, onclick: () => choose(k) }, el("span", { class: "wf-badge" }, icon(v.icon)), el("span", { class: "wf-words" }, el("b", {}, t(v.title)), el("small", {}, t(v.hint)))); b.addEventListener("dragstart", e => e.dataTransfer.setData("text/x-wf", k)); return b; })] : []; });
    }

    // ---- pointer
    canvas.addEventListener("pointerdown", ev => {
        if (ev.button > 1) return;
        const port = ev.target.closest(".wf-port"), hit = ev.target.closest(".wf-node"), from = { x: ev.clientX, y: ev.clientY };
        if (port && hit && !readOnly) {
            const id = hit.dataset.node, p = port.dataset.port, a = portAt(node(id), p), ghost = svg("path", { class: "wf-wire ghost" }); let moved = false;
            ev.preventDefault(); wires.append(ghost);
            drag(ev, e => { moved ||= Math.hypot(e.clientX - from.x, e.clientY - from.y) > 5; ghost.setAttribute("d", curve(a, point(e))); }, e => {
                ghost.remove(); const over = document.elementFromPoint(e.clientX, e.clientY)?.closest(".wf-node");
                if (!moved) pick(e.clientX, e.clientY, k => addAfter(k, id, p));
                else if (over && world.contains(over)) { if (over.dataset.node !== "start") connect(id, p, over.dataset.node); }
                else if (canvas.contains(document.elementFromPoint(e.clientX, e.clientY))) { const at = point(e); pick(e.clientX, e.clientY, k => add(k, { x: at.x - W / 2, y: at.y }, id, p)); }
            });
            return;
        }
        if (hit && ev.button === 0) {
            const id = hit.dataset.node; link = null;
            if (ev.shiftKey || ev.ctrlKey || ev.metaKey) { if (!selection.delete(id)) selection.add(id); } else if (!selection.has(id)) selection = new Set([id]);
            tab = run && runsOf(id).length ? "run" : "step"; render(); world.querySelector(`[data-node="${CSS.escape(id)}"]`)?.focus({ preventScroll: true });
            const items = [...selection].filter(i => i !== "start").map(i => ({ n: node(i), x: node(i).x, y: node(i).y })); let done = false;
            if (!readOnly && items.length) drag(ev, e => { const dx = (e.clientX - from.x) / view.k, dy = (e.clientY - from.y) / view.k; if (!done && Math.hypot(dx, dy) < 4) return; if (!done) { done = true; edit(() => { }); } for (const i of items) { i.n.x = snap(i.x + dx); i.n.y = snap(i.y + dy); } renderCanvas(); changed(); });
            return;
        }
        canvas.focus();
        if (ev.shiftKey) {
            const a = point(ev), m = el("div", { class: "wf-marquee" }); world.append(m);
            drag(ev, e => { const b = point(e); Object.assign(m.style, { left: Math.min(a.x, b.x) + "px", top: Math.min(a.y, b.y) + "px", width: Math.abs(a.x - b.x) + "px", height: Math.abs(a.y - b.y) + "px" }); selection = new Set(design.nodes.filter(n => n.x < Math.max(a.x, b.x) && n.x + W > Math.min(a.x, b.x) && n.y < Math.max(a.y, b.y) && n.y + H > Math.min(a.y, b.y)).map(n => n.id)); }, () => { m.remove(); render(); });
            return;
        }
        const v = { ...view }; let moved = false;
        drag(ev, e => { moved = true; view.x = v.x + e.clientX - from.x; view.y = v.y + e.clientY - from.y; renderCanvas(); }, () => { if (!moved) { selection = new Set(["start"]); link = null; render(); } });
    });
    function drag(ev, move, end) {
        const stop = e => { removeEventListener("pointermove", move); removeEventListener("pointerup", stop); removeEventListener("pointercancel", stop); end?.(e); };
        addEventListener("pointermove", move); addEventListener("pointerup", stop); addEventListener("pointercancel", stop);
    }
    canvas.addEventListener("wheel", ev => { ev.preventDefault(); const r = canvas.getBoundingClientRect(); if (ev.ctrlKey || ev.metaKey) zoom(Math.exp(-ev.deltaY / 400), { x: ev.clientX - r.left, y: ev.clientY - r.top }); else { view.x -= ev.shiftKey ? ev.deltaY : ev.deltaX; view.y -= ev.shiftKey ? 0 : ev.deltaY; renderCanvas(); } }, { passive: false });
    canvas.addEventListener("dragover", ev => { if (ev.dataTransfer.types.includes("text/x-wf")) ev.preventDefault(); });
    canvas.addEventListener("drop", ev => {
        const k = ev.dataTransfer.getData("text/x-wf"); if (!k || readOnly) return; ev.preventDefault();
        const over = ev.target.closest(".wf-node"); if (over) addAfter(k, over.dataset.node); else { const p = point(ev); add(k, { x: p.x - W / 2, y: p.y - H / 2 }); }
    });
    canvas.addEventListener("focusin", ev => { const id = ev.target.dataset?.node; if (id && !selection.has(id) && ev.target.matches(":focus-visible")) { selection = new Set([id]); link = null; render(); } });
    root.addEventListener("keydown", ev => {
        const typing = ev.target.matches("input,textarea,select"), mod = ev.ctrlKey || ev.metaKey, key = ev.key.toLowerCase();
        if (mod && !typing && key === "z") { ev.preventDefault(); ev.shiftKey ? restore(redo, undo) : restore(undo, redo); return; }
        if (mod && !typing && key === "y") { ev.preventDefault(); restore(redo, undo); return; }
        if (typing || !canvas.contains(ev.target)) return;
        const by = { arrowleft: [-1, 0], arrowright: [1, 0], arrowup: [0, -1], arrowdown: [0, 1] }[key];
        if (mod && key === "a") selection = new Set(design.nodes.map(n => n.id)), render();
        else if (mod && key === "c") copy(); else if (mod && key === "x") copy(), remove(); else if (mod && key === "v") paste(); else if (mod && key === "d") copy(), paste();
        else if (key === "delete" || key === "backspace") remove();
        else if (key === "+" || key === "=") zoom(1.2); else if (key === "-") zoom(1 / 1.2); else if (key === "0") fit();
        else if (key === "enter") inspector.querySelector("input,select,textarea")?.focus();
        else if (key === "insert" && selection.size === 1) { const r = world.querySelector(".wf-node.selected").getBoundingClientRect(); pick(r.left, r.bottom, k => addAfter(k, [...selection][0])); }
        else if (by && ev.altKey) edit(() => { for (const id of selection) if (id !== "start") { node(id).x += by[0] * GRID; node(id).y += by[1] * GRID; } }, "move"), renderCanvas();
        else if (by) { const a = node([...selection][0] ?? "start"), best = [start(), ...design.nodes].filter(n => n.id !== a.id).map(n => ({ n, along: (n.x - a.x) * by[0] + (n.y - a.y) * by[1], side: Math.abs((n.x - a.x) * by[1]) + Math.abs((n.y - a.y) * by[0]) })).filter(c => c.along > 5).sort((p, q) => p.along + 2 * p.side - q.along - 2 * q.side)[0]; if (best) { selection = new Set([best.n.id]); link = null; render(); reveal(best.n.id); world.querySelector(".wf-node.selected")?.focus({ preventScroll: true }); } }
        else return;
        ev.preventDefault();
    });

    // ---- toolbar and palette
    function renderBar() {
        const b = (label, text, act, off) => el("button", { type: "button", title: t(label), "aria-label": t(label), disabled: !!off, onclick: act }, text);
        const bad = issues.length;
        bar.replaceChildren(...[
            !readOnly && b("Undo (Ctrl+Z)", "↶", () => restore(undo, redo), !undo.length), !readOnly && b("Redo (Ctrl+Y)", "↷", () => restore(redo, undo), !redo.length), !readOnly && b("Delete", "🗑", remove, !link && [...selection].every(i => i === "start")),
            b("Zoom out", "−", () => zoom(1 / 1.2)), el("span", { class: "wf-zoom" }, Math.round(view.k * 100) + "%"), b("Zoom in", "+", () => zoom(1.2)), b("Show everything", "⛶", fit), !readOnly && b("Arrange", "⌗ " + t("Arrange"), () => { edit(place); render(); fit(); }),
            el("span", { class: "wf-grow" }), bad > 0 && el("button", { type: "button", class: "wf-bad", onclick: () => { const i = issues.find(x => x.node && node(x.node)) ?? null; if (i) { selection = new Set([i.node]); link = null; tab = "step"; render(); reveal(i.node); } } }, t(bad === 1 ? "1 problem" : "{0} problems", bad)), run && el("button", { type: "button", onclick: () => setRun(null) }, t("Close the run"))].filter(Boolean));
    }
    function renderPalette() {
        if (readOnly) { palette.hidden = true; return; }
        const search = el("input", { type: "search", placeholder: t("Search steps"), "aria-label": t("Search steps") }), box = el("div", {});
        const fill = () => box.replaceChildren(...kindButtons(search.value, k => addAfter(k, [...selection].at(-1) ?? "start")));
        search.addEventListener("input", fill); fill(); palette.replaceChildren(search, box);
    }

    // ---- values that earlier steps offer
    const typeOf = key => catalog.types.find(x => x.key === key);
    const subject = () => typeOf(wf.trigger === "Event" ? (wf.eventPattern ?? "").replace(/\.[^.]*$/, "") : wf.source);
    function names(id) {
        const result = []; const put = (g, n, l) => result.push({ group: g, name: n, label: l });
        for (const x of design.form ?? []) put(t("Start form"), x.name, x.label);
        const s = subject(); for (const x of s?.fields ?? []) put(s.title, x.name, x.title);
        if (s) put(s.title, "id", "Id"); if (s?.document) put(s.title, "lines", t("Lines"));
        const back = new Set(), todo = [id]; while (todo.length) for (const l of design.links.filter(l => l.to === todo[0] || false).concat((todo.shift(), []))) if (!back.has(l.from)) { back.add(l.from); todo.push(l.from); }
        for (const n of design.nodes.filter(n => back.has(n.id) || n.id === id && n.kind === "ForEach")) {
            const i = n.input ?? {}, p = n.name ? n.name + "_" : null, g = title(n);
            if (n.kind === "Set") for (const k of Object.keys(i)) put(g, k, k);
            if (n.kind === "ForEach") { const q = (n.name || "item") + "_"; put(g, q + "number", t("Number")); const src = design.nodes.find(m => m.name && n.target === m.name + "_items"); for (const x of typeOf(src?.target)?.fields ?? []) put(g, q + x.name, x.title); }
            if (!p) continue;
            if (n.kind === "Task") { put(g, p + "choice", t("Choice")); put(g, p + "comment", t("Comment")); put(g, p + "by", t("Answered by")); for (const x of i.form ?? []) put(g, p + x.name, x.label); }
            if (n.kind === "Find") { put(g, p + "count", t("Number of records")); put(g, p + "items", t("All records")); }
            if (["Find", "Create", "Convert", "Update"].includes(n.kind)) { put(g, p + "id", "Id"); for (const x of typeOf(n.target)?.fields ?? []) put(g, p + x.name, x.title); }
            if (n.kind === "Function") for (const k of Object.keys(catalog.functions.find(x => x.key === n.target)?.output?.properties ?? { value: 1 })) put(g, p + k, k);
            if (n.kind === "Http") put(g, p + "status", "status"); for (const k of Object.keys(n.sample ?? {})) if (!result.some(r => r.name === p + k)) put(g, p + k, k);
        }
        put(t("General"), "today", t("Today")); put(t("General"), "user", t("Person who runs it")); put(t("General"), "error", t("Message of the last error"));
        return result;
    }

    // ---- inspector
    const row = (label, ...control) => el("label", { class: "wf-field" }, el("span", {}, label), ...control);
    const listId = k => `${uid}-${k}`;
    const datalist = (k, items) => el("datalist", { id: listId(k) }, items.map(([v, l]) => el("option", { value: v }, l)));
    function input(current, set, { area, hint, options: opts, expr } = {}) {
        const e = el(area ? "textarea" : "input", { placeholder: hint ?? "", rows: area ? 3 : undefined, list: opts, class: expr ? "wf-code" : "", disabled: readOnly, spellcheck: expr ? "false" : undefined, oninput: () => set(e.value), onfocus: () => { lastInput = { e, expr }; }, onchange: () => { before = null; } });
        e.value = current ?? ""; return e;
    }
    const select = (current, items, set) => { const e = el("select", { disabled: readOnly, onchange: () => set(e.value) }, items.map(([v, l]) => el("option", { value: v }, l))); if (!items.some(([v]) => v === (current ?? ""))) e.prepend(el("option", { value: current ?? "" }, current || "…")); e.value = current ?? ""; return e; };
    const patch = (n, key, change, again = false) => { edit(() => change(n), n.id + key); renderCanvas(); renderBar(); if (again) renderInspector(); };
    const put = (n, key, v) => { n.input ??= {}; if (v === "" || v === undefined) delete n.input[key]; else n.input[key] = v; };
    const parse = s => { if (s === "true" || s === "false") return s === "true"; if (/^\s*[\[{]["\[{\s\]}]/.test(s)) try { return JSON.parse(s); } catch { /* text */ } return s; };
    const show = v => typeof v === "string" ? v : v === undefined || v === null ? "" : JSON.stringify(v);

    function field(n, x) {
        const isTarget = x.key === "$target", current = isTarget ? n.target : n.input?.[x.key], set = (v, again) => patch(n, x.key, m => isTarget ? m.target = v : put(m, x.key, v), again);
        const label = t(x.label), hint = x.hint;
        const choose = (items, again = true) => [row(label, select(current, [["", "…"], ...items], v => set(v, again)))];
        switch (x.type) {
            case "area": return [row(label, input(current, set, { area: true, hint }))];
            case "expr": return [row(label, input(current, set, { hint, expr: true }))];
            case "choice": return [row(label, select(current, x.options.map(o => [o, o === "" && !x.names ? "…" : t(x.names?.[o] ?? o)]), set))];
            case "list": return [row(label, input(list(current).join(", "), v => set(v.split(",").map(s => s.trim()).filter(Boolean)), { hint }))];
            case "type": { let all = catalog.types; if (x.can) all = all.filter(y => y[x.can]); if (x.document) all = all.filter(y => y.document); if (x.converts) { const from = subject(); all = all.filter(y => from ? from.convertsTo?.includes(y.key) : catalog.types.some(z => z.convertsTo?.includes(y.key))); } return choose(all.map(y => [y.key, y.title])); }
            case "function": return [...choose(catalog.functions.map(y => [y.key, y.title])), el("p", { class: "wf-hint" }, catalog.functions.find(y => y.key === n.target)?.description ?? "")];
            case "report": return [row(label, select(current, [["", "…"], ...catalog.reports.map(y => [y.key, y.title])], set))];
            case "connection": return [...choose(catalog.connections.map(y => [y.code, y.name])), !catalog.connections.length && el("p", { class: "wf-hint" }, t("An administrator adds connections under Administration."))];
            case "workflow": return choose(catalog.workflows.map(y => [y.code, y.name]));
            case "event": return [row(label, input(current, v => set(v), { options: listId("events"), hint }), datalist("events", catalog.events.map(e => [e, ""])))];
            case "people": return [row(label, input(current, set, { options: listId("people"), hint: "role:Finance, budi, manager" }), datalist("people", [["manager", t("Manager of the person who started it")], ...catalog.roles.map(r => ["role:" + r, r]), ...catalog.users.map(u => [u.userName, u.displayName])]))];
            case "list-name": return [row(label, input(current, v => set(v), { options: listId("lists"), hint }), datalist("lists", names(n.id).filter(y => /(^|_)(lines|items)$/.test(y.name)).map(y => [y.name, y.group])))];
            case "json": return [row(label, input(show(current), v => set(parse(v)), { area: true, expr: true, hint: '{ "number": "{docNo}" }' }))];
            case "object": return values(n, label, () => n.input?.[x.key] ?? {}, (m, o) => put(m, x.key, Object.keys(o).length ? o : undefined), [], x.key);
            case "form": return form(label, () => n.input?.form ?? [], v => patch(n, "form", m => put(m, "form", v.length ? v : undefined)));
            case "values": {
                const skip = new Set([...(x.except ?? [])]);
                const known = x.of === "function" ? Object.keys(catalog.functions.find(y => y.key === n.target)?.input?.properties ?? {}).map(k => [k, k]) : x.of === "target" ? (typeOf(n.target) ?? (n.kind === "Update" ? subject() : null))?.fields.filter(y => !y.readOnly).map(y => [y.name, y.title]).concat([["lines", t("Lines")]], x.id ? [["id", "Id"]] : []) ?? [] : [];
                return values(n, label, () => Object.fromEntries(Object.entries(n.input ?? {}).filter(([k]) => !skip.has(k))), (m, o) => { m.input = { ...Object.fromEntries(Object.entries(m.input ?? {}).filter(([k]) => skip.has(k))), ...o }; }, known, "values");
            }
            default: return [row(label, input(current, set, { hint }))];
        }
    }
    function values(n, label, get, set, known, key) {
        const rows = Object.entries(get()).map(([k, v]) => [k, show(v)]), box = el("div", { class: "wf-values" }), id = listId("k-" + key);
        const save = () => patch(n, key, m => set(m, Object.fromEntries(rows.filter(r => r[0].trim()).map(r => [r[0].trim(), parse(r[1])]))));
        const draw = () => box.replaceChildren(...rows.map((r, i) => el("div", { class: "wf-value" }, input(r[0], v => { r[0] = v; save(); }, { options: id, hint: t("Name") }), input(r[1], v => { r[1] = v; save(); }, { hint: "{docNo}, =total * 2" }), !readOnly && el("button", { type: "button", "aria-label": t("Remove"), onclick: () => { rows.splice(i, 1); save(); draw(); } }, "×"))), ...(readOnly ? [] : [el("button", { type: "button", class: "wf-link", onclick: () => { rows.push(["", ""]); draw(); box.querySelectorAll(".wf-value input")[rows.length * 2 - 2].focus(); } }, t("Add value"))]));
        draw(); return [el("div", { class: "wf-field" }, el("span", {}, label), datalist("k-" + key, known), box)];
    }
    function form(label, get, set) {
        const rows = get().map(r => ({ ...r })), box = el("div", { class: "wf-values" }), types = ["Text", "LongText", "Number", "Date", "YesNo", "Choice"];
        const save = () => set(rows.filter(r => r.name || r.label).map(r => ({ ...r, name: r.name || (r.label ?? "").replace(/[^a-zA-Z0-9]+(.)?/g, (_, c) => (c ?? "").toUpperCase()).replace(/^[^a-zA-Z]+/, "").replace(/^./, c => c.toLowerCase()) })));
        const draw = () => box.replaceChildren(...rows.map((r, i) => el("div", { class: "wf-question" }, input(r.label, v => { r.label = v; save(); }, { hint: t("Question") }), input(r.name, v => { r.name = v; save(); }, { hint: t("Name") }), select(r.type ?? "Text", types.map(y => [y, t(y === "Number" ? "Numeric value" : y)]), v => { r.type = v; save(); draw(); }), r.type === "Choice" && input((r.options ?? []).join(", "), v => { r.options = list(v); save(); }, { hint: t("Choices") }), el("label", {}, el("input", { type: "checkbox", checked: !!r.required, disabled: readOnly, onchange: e => { r.required = e.target.checked; save(); } }), " ", t("Required")), !readOnly && el("button", { type: "button", "aria-label": t("Remove"), onclick: () => { rows.splice(i, 1); save(); draw(); } }, "×"))), ...(readOnly ? [] : [el("button", { type: "button", class: "wf-link", onclick: () => { rows.push({ label: "", type: "Text" }); draw(); } }, t("Add question"))]));
        draw(); return [el("div", { class: "wf-field" }, el("span", {}, label), box)];
    }
    function insertList(id) {
        const all = names(id), groups = [...new Set(all.map(a => a.group))];
        return el("details", { class: "wf-insert" }, el("summary", {}, t("Values you can use")), el("p", { class: "wf-hint" }, t("Click in a field first, then on a value. Start with = to calculate.")), ...groups.map(g => el("div", {}, el("h5", {}, g), ...all.filter(a => a.group === g).map(a => el("button", { type: "button", title: a.name, onmousedown: e => e.preventDefault(), onclick: () => {
            if (!lastInput?.e.isConnected || readOnly) return; const { e, expr } = lastInput, text = expr || e.value.startsWith("=") ? a.name : `{${a.name}}`, s = e.selectionStart ?? e.value.length;
            e.setRangeText(text, s, e.selectionEnd ?? s, "end"); e.dispatchEvent(new Event("input")); e.focus();
        } }, a.label)))));
    }
    const top = (key, label, opts = {}) => row(t(label), opts.items ? select(wf[key], opts.items, v => { edit(() => { wf[key] = v; }, "wf" + key); render(); }) : input(wf[key], v => { edit(() => { wf[key] = opts.number ? Number(v) || 0 : v; }, "wf" + key); renderCanvas(); }, opts), opts.list);
    function startFields() {
        const e = wf.trigger === "Event";
        return [top("name", "Name of the workflow"), top("trigger", "Starts with", { items: ["Event", "Schedule", "Manual", "Webhook"].map(x => [x, t(x === "Manual" ? "By hand" : x)]) }),
            e && top("eventPattern", "Event", { options: listId("ev"), hint: "sales-orders.approved", list: datalist("ev", catalog.events.map(x => [x, ""])) }),
            wf.trigger === "Schedule" && top("frequency", "Frequency", { items: ["Daily", "Weekly", "Monthly"].map(x => [x, t(x)]) }), wf.trigger === "Schedule" && wf.frequency !== "Daily" && top("day", "Day (week: 1 = Monday, month: date)", { number: true }), wf.trigger === "Schedule" && top("hour", "Hour (0-23)", { number: true }),
            ["Schedule", "Manual"].includes(wf.trigger) && top("source", "For each record of type", { items: [["", "…"], ...catalog.types.map(x => [x.key, x.title])] }), ["Schedule", "Manual"].includes(wf.trigger) && wf.source && top("filter", "Filter", { hint: "status=Posted; total=>1000000" }),
            wf.trigger === "Webhook" && el("p", { class: "wf-hint" }, options.hookUrl ? el("code", {}, options.hookUrl) : t("The address appears after the workflow has been published.")),
            top("condition", "Only when", { expr: true, hint: "total > 10000000" }), ...(wf.trigger === "Manual" ? form(t("Questions before it starts"), () => design.form ?? [], v => { edit(() => { design.form = v; }, "form"); }) : []),
            !readOnly && el("label", { class: "wf-check" }, el("input", { type: "checkbox", checked: wf.active !== false, onchange: x => { edit(() => { wf.active = x.target.checked; }); } }), " ", t("Active once it is published")), insertList("start")];
    }
    function stepFields(n) {
        const k = KINDS[n.kind];
        return [row(t("Label"), input(n.note, v => patch(n, "note", m => { m.note = v || undefined; }), { hint: t(k.title) })), ...k.fields.flatMap(x => field(n, x)),
            el("details", { class: "wf-more", open: !!(n.name || n.when || n.retry || n.sample) }, el("summary", {}, t("More settings")),
                n.kind !== "Set" && row(t("Result name"), input(n.name, v => patch(n, "name", m => { m.name = v || undefined; }), { hint: "order" })), n.name && n.kind !== "Set" && el("p", { class: "wf-hint" }, t("Later steps use the result as {0}", `{${n.name}_…}`)),
                ports(n).includes("next") && row(t("Only when"), input(n.when, v => patch(n, "when", m => { m.when = v || undefined; }), { expr: true, hint: "total > 10000000" })),
                ["Http", "Email", "Function"].includes(n.kind) && row(t("Repeat after an error (times)"), input(n.retry, v => patch(n, "retry", m => { m.retry = Math.min(10, Math.max(0, parseInt(v) || 0)); }))),
                ["Http", "Function", "Task", "Workflow", "Wait"].includes(n.kind) && row(t("Sample result for trying"), input(show(n.sample), v => patch(n, "sample", m => { const s = parse(v); m.sample = s && typeof s === "object" && !Array.isArray(s) ? s : undefined; }), { area: true, expr: true, hint: '{ "total": 5 }' }))), insertList(n.id)];
    }
    function runFields(n) {
        const all = runsOf(n.id); if (!all.length) return [el("p", { class: "wf-hint" }, t("This step was not reached."))];
        const json = v => typeof v === "string" ? v : JSON.stringify(v, null, 2);
        return all.slice(-50).reverse().map(l => el("div", { class: "wf-run" + (l.failed ? " failed" : "") }, el("b", {}, t(l.result)), l.at && el("small", {}, new Date(l.at).toLocaleString(options.language)), l.input && el("details", {}, el("summary", {}, t("Input")), el("pre", {}, json(l.input))), l.output && el("details", { open: all.length === 1 }, el("summary", {}, t("Output")), el("pre", {}, json(l.output)))));
    }
    function renderInspector() {
        const open = inspector.querySelector(".wf-insert")?.open, scroll = inspector.scrollTop, id = selection.size === 1 ? [...selection][0] : null, n = id && node(id), k = n && KINDS[n.kind];
        if (link) { inspector.replaceChildren(el("h3", {}, t("Connection")), el("p", {}, `${title(node(link.from))} → ${title(node(link.to))}`), el("p", { class: "wf-hint" }, portName(link.port)), readOnly ? "" : el("button", { type: "button", onclick: remove }, t("Delete"))); return; }
        if (!n) { inspector.replaceChildren(el("h3", {}, t("{0} steps selected", selection.size)), readOnly ? "" : el("button", { type: "button", onclick: remove }, t("Delete"))); return; }
        const head = el("h3", { class: "g-" + (k?.group ?? "start").toLowerCase() }, el("span", { class: "wf-badge" }, icon(k?.icon ?? START_ICON)), n.kind === "Start" ? t("Start") : t(k?.title ?? n.kind));
        const tabs = run && id !== "start" && el("div", { class: "wf-tabs", role: "tablist" }, ...[["run", "Run"], ["step", "Step"]].map(([key, l]) => el("button", { type: "button", role: "tab", "aria-selected": String(tab === key), onclick: () => { tab = key; renderInspector(); } }, t(l))));
        const own = issues.filter(i => i.node === id || id === "start" && !i.node);
        inspector.replaceChildren(head, ...(tabs ? [tabs] : []), ...own.map(i => el("p", { class: "wf-issue" }, t(i.message))), ...(run && tab === "run" && id !== "start" ? runFields(n) : (n.kind === "Start" ? startFields() : k ? stepFields(n) : [])).filter(Boolean));
        const d = inspector.querySelector(".wf-insert"); if (d) d.open = !!open; inspector.scrollTop = scroll;
    }
    function render() { renderCanvas(); renderBar(); renderInspector(); }

    function setIssues(list) { issues = list ?? []; renderCanvas(); renderBar(); if (!inspector.contains(document.activeElement)) renderInspector(); }
    /** Shows a run: { log: [{ node, result, port, input, output, at, failed }], waiting: [node id] }. Null shows the design again. */
    function setRun(r) { run = r; tab = r ? "run" : "step"; if (r && selection.has("start")) { const bad = r.log.find(l => l.failed)?.node; if (bad && node(bad)) selection = new Set([bad]); } render(); options.onRun?.(r); }

    setWorkflow(options.workflow ?? { steps: [] }); renderPalette();
    const observer = new ResizeObserver(() => renderCanvas()); observer.observe(canvas);
    return { get: value, set: setWorkflow, setIssues, setRun, fit, refresh: w => { wf = { ...wf, ...w }; render(); }, destroy: () => { observer.disconnect(); clearTimeout(changeTimer); root.replaceChildren(); } };
}
