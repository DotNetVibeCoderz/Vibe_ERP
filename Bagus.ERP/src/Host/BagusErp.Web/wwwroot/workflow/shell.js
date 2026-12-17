// The workflow page around the canvas: drafts, publishing, trying and runs. It talks to the ERP through host.api only, so the same page works
// in the web app, in VS Code and in `bagus workflow design`.
//
// host = {
//   api(method, path, body)  -> parsed answer; throws an Error with a readable message
//   id, template, run        -> what to open: a saved workflow, a ready-made one, a run of it
//   file: { workflow, save(workflow) }  -> edit a file instead of a saved workflow
//   back, onCreated(id), origin, language
// }
import { mount, toDesign } from "./designer.js";

const el = (tag, props = {}, ...children) => {
    const e = document.createElement(tag);
    for (const [k, v] of Object.entries(props)) { if (v === undefined || v === null || v === false) continue; if (k.startsWith("on")) e.addEventListener(k.slice(2), v); else if (k === "class") e.className = v; else if (k in e && typeof v !== "string") e[k] = v; else e.setAttribute(k, v === true ? "" : v); }
    e.append(...children.flat().filter(c => c !== null && c !== undefined && c !== false)); return e;
};
const FIELDS = ["name", "trigger", "eventPattern", "frequency", "day", "hour", "source", "filter", "condition", "active"];
const BADGE = { Done: "ok", Failed: "failed", Cancelled: "idle", Skipped: "idle", Waiting: "waiting", Running: "waiting", Queued: "waiting" };

export async function openWorkflow(root, host) {
    root.classList.add("wfs"); root.replaceChildren(el("p", { class: "wf-loading" }, "…"));
    const catalog = await host.api("GET", "workflows/catalog");
    const texts = catalog.texts ?? {}, t = (s, ...a) => (texts[s] ?? s).replace(/\{(\d)\}/g, (m, i) => a[i] ?? m);
    /** Results of steps are short English sentences with a number or a value in them. */
    const STARTS = ["would be sent to", "would call", "would be called with", "would start", "would wait until", "would wait for", "created", "attached", "published", "started"];
    const phrase = s => {
        if (texts[s]) return texts[s];
        const start = STARTS.find(x => s.startsWith(x + " ")); if (start) return t(start + " {0}", s.slice(start.length + 1));
        const n = s.match(/\d+/); return n ? t(s.replace(n[0], "{0}"), n[0]) : s;
    };
    let record = null, dirty = false, designer, checkTimer = 0, runs = [], shownRun = null, timer = 0, gone = false, trying = { record: null, input: "{}", answers: {} };
    const status = el("span", { class: "wf-status", role: "status" }), head = el("header", { class: "wf-head" }), stage = el("div", { class: "wf-stage" }), drawer = el("section", { class: "wf-drawer", hidden: true }), toast = el("div", { class: "wf-toast", role: "alert", hidden: true });
    root.replaceChildren(head, stage, drawer, toast);

    /** Editors that cannot show browser dialogs pass their own. */
    const ask = host.confirm ?? (text => Promise.resolve(confirm(text)));
    const say = (text, bad = false) => { toast.textContent = text; toast.className = "wf-toast" + (bad ? " bad" : ""); toast.hidden = false; clearTimeout(say.timer); say.timer = setTimeout(() => toast.hidden = true, bad ? 9000 : 3000); };
    const run = act => async ev => { const b = ev?.currentTarget; if (b) b.disabled = true; try { await act(); } catch (e) { say(e.message, true); } finally { if (b) b.disabled = false; } };
    const parse = s => { try { return typeof s === "string" ? JSON.parse(s) : s; } catch { return null; } };

    /** Ready-made workflows come in English; the texts in them are translated once, when they are opened. */
    function translated(fields) {
        const d = toDesign(structuredClone(fields.steps)), texts = ["title", "text", "subject", "body", "within", "remind"];
        for (const x of d.form) x.label = t(x.label);
        for (const n of d.nodes) {
            if (n.note) n.note = t(n.note); for (const k of texts) if (typeof n.input?.[k] === "string") n.input[k] = t(n.input[k]);
            for (const x of n.input?.form ?? []) x.label = t(x.label);
            if (Array.isArray(n.input?.choices)) { for (const l of d.links) if (l.from === n.id && n.input.choices.includes(l.port)) l.port = t(l.port); n.input.choices = n.input.choices.map(c => t(c)); }
        }
        return { ...fields, steps: d };
    }

    // ---- the workflow as it is edited: the draft if there is one, otherwise what is published
    const published = r => ({ ...Object.fromEntries(FIELDS.map(k => [k, r[k]])), steps: r.steps });
    const current = r => { const d = parse(r.draft); return d?.steps ? { ...published(r), ...d } : d ? { ...published(r), steps: d } : published(r); };
    const trim = w => Object.fromEntries(Object.entries(w).filter(([k]) => FIELDS.includes(k) || k === "steps"));
    const body = () => { const w = trim(designer.get()); if (!String(w.name ?? "").trim()) throw new Error(t("Give the workflow a name first.")); for (const k of ["source", "filter", "condition"]) w[k] ||= null; return w; };

    function edit(workflow, readOnly = false) {
        designer?.destroy();
        designer = mount(stage, { workflow, catalog, texts, language: host.language, readOnly, hookUrl: record?.hookKey ? `${host.origin ?? location.origin}/api/v1/hooks/${record.hookKey}` : null, onChange: () => { dirty = true; renderHead(); check(); }, onRun: r => { if (!r && shownRun) closeRun(); } });
        if (!readOnly) check(0);
    }
    function check(wait = 500) {
        clearTimeout(checkTimer);
        checkTimer = setTimeout(async () => {
            if (gone || shownRun) return; const w = designer.get();
            try { const found = await host.api("POST", "workflows/check", w.steps); if (!shownRun) designer.setIssues(w.steps.nodes.length ? found : []); } catch { /* the next change checks again */ }
        }, wait);
    }

    async function load(id) {
        record = await host.api("GET", "workflows/" + id); dirty = false;
        edit(current(record)); renderHead();
    }
    const saveDraft = run(async () => {
        const w = body();
        if (host.file) { await host.file.save({ ...host.file.workflow, ...w }); dirty = false; renderHead(); say(t("Saved")); return; }
        if (record) { record = await host.api("PUT", "workflows/" + record.id, { draft: JSON.stringify(w), version: record.version }); }
        else { record = await host.api("POST", "workflows", { ...w, steps: "[]", draft: JSON.stringify(w) }); host.onCreated?.(record.id); }
        dirty = false; renderHead(); say(t("Draft saved. It does not run until it is published."));
    });
    const publish = run(async () => {
        const w = body(), sent = { ...w, steps: JSON.stringify(w.steps), draft: null };
        if (host.file) {
            await host.file.save({ ...host.file.workflow, ...w });
            const code = host.file.workflow.code; if (!code) throw new Error(t("Give the file a \"code\" first."));
            const known = (await host.api("GET", "workflows?f.code=" + encodeURIComponent("=" + code))).items.find(x => x.code === code);
            await (known ? host.api("PUT", "workflows/" + known.id, sent) : host.api("POST", "workflows", { ...sent, code }));
        } else if (record) record = await host.api("PUT", "workflows/" + record.id, { ...sent, version: record.version });
        else { record = await host.api("POST", "workflows", sent); host.onCreated?.(record.id); }
        dirty = false; designer.refresh({ active: w.active }); renderHead();
        if (record?.hookKey) edit(current(record));
        say(t("Published. New runs use this version; runs that are under way keep theirs."));
    });

    // ---- heading
    function renderHead() {
        const b = (label, act, main = false, off = false) => el("button", { type: "button", class: main ? "main" : "", disabled: off, onclick: act }, t(label));
        const w = shownRun ? record ?? {} : designer.get(), canEdit = !shownRun;
        status.textContent = dirty ? t("Not saved yet") : host.file ? t("File") : !record ? t("New") : record.draft ? record.revision ? t("Draft, version {0} is published", record.revision) : t("Draft") : record.active ? t("Version {0} is published", record.revision) : t("Version {0}, switched off", record.revision);
        status.className = "wf-status" + (dirty ? " dirty" : "");
        head.replaceChildren(...[
            host.back && el("button", { type: "button", class: "wf-back", "aria-label": t("All workflows"), title: t("All workflows"), onclick: async () => { if (!dirty || await ask(t("Leave without saving?"))) { dirty = false; host.back(); } } }, "←"),
            el("h1", {}, w.name || t("New workflow")), status, el("span", { class: "wf-grow" }),
            b("Try", () => openDrawer("try")), record && b("Runs", () => openDrawer("runs")),
            record && record.trigger === "Manual" && record.revision > 0 && record.active && b("Start now", () => openDrawer("start")),
            canEdit && b("Save", saveDraft), canEdit && b("Publish", publish, true)].filter(Boolean));
    }

    // ---- try, start and runs
    function openDrawer(what) {
        drawer.hidden = false; drawer.dataset.what = what;
        const close = el("button", { type: "button", class: "wf-close", "aria-label": t("Close"), onclick: () => { drawer.hidden = true; clearTimeout(timer); } }, "×"), content = el("div", { class: "wf-drawer-body" });
        drawer.replaceChildren(el("header", {}, el("h2", {}, t({ try: "Try it", start: "Start now", runs: "Latest runs" }[what])), close), content);
        ({ try: drawTry, start: drawStart, runs: drawRuns })[what](content);
    }
    const subject = w => catalog.types.find(x => x.key === (w.trigger === "Event" ? (w.eventPattern ?? "").replace(/\.[^.]*$/, "") : w.source));
    function recordField(type, set) {
        const id = "wfr" + Math.random().toString(36).slice(2), options = el("datalist", { id }), found = new Map(); let wait = 0;
        const box = el("input", { list: id, placeholder: t("Type a number or name"), oninput: () => {
            const hit = found.get(box.value); set(hit ?? (/^[0-9a-f-]{36}$/i.test(box.value) ? box.value : null)); if (hit) return;
            clearTimeout(wait); wait = setTimeout(async () => { const r = await host.api("GET", `${type.key}/lookup?search=${encodeURIComponent(box.value)}`).catch(() => []); found.clear(); for (const x of r) found.set([...new Set([x.code, x.name])].filter(Boolean).join(" · "), x.id); options.replaceChildren(...[...found.keys()].map(v => el("option", { value: v }))); }, 200);
        } });
        box.dispatchEvent(new Event("input"));
        return el("label", { class: "wf-field" }, el("span", {}, t(type.title)), box, options);
    }
    /** Fields for a form. Returns the elements; values are written to the target object. */
    function formFields(form, target) {
        return form.map(x => {
            const set = v => { if (v === "" || v === null) delete target[x.name]; else target[x.name] = v; };
            const input = x.type === "LongText" ? el("textarea", { rows: 3, oninput: e => set(e.target.value) }) : x.type === "YesNo" ? el("select", { onchange: e => set(e.target.value === "" ? "" : e.target.value === "true") }, el("option", { value: "" }, "…"), el("option", { value: "true" }, t("Yes")), el("option", { value: "false" }, t("No")))
                : x.type === "Choice" ? el("select", { onchange: e => set(e.target.value) }, el("option", { value: "" }, "…"), (x.options ?? []).map(o => el("option", { value: o }, o))) : el("input", { type: x.type === "Number" ? "number" : x.type === "Date" ? "date" : "text", step: "any", oninput: e => set(e.target.value) });
            return el("label", { class: "wf-field" }, el("span", {}, x.label + (x.required ? " *" : "")), input);
        });
    }
    function drawTry(box) {
        const w = designer.get(), type = subject(w), tasks = w.steps.nodes.filter(n => n.kind === "Task"), form = w.trigger === "Manual" ? w.steps.form ?? [] : [], values = {}, out = el("div", { class: "wf-result" });
        const choices = n => { const c = Array.isArray(n.input?.choices) ? n.input.choices : String(n.input?.choices ?? "").split(",").map(s => s.trim()).filter(Boolean); return [...(c.length ? c : ["Done"]), "expired"]; };
        box.replaceChildren(el("p", { class: "wf-hint" }, t("Carries out the steps as they are now and then undoes everything. People, emails and web services are left alone.")),
            el("div", { class: "wf-try" }, type && recordField(type, v => trying.record = v), ...formFields(form, values),
                !type && !form.length && el("label", { class: "wf-field wide" }, el("span", {}, t("Content of the event (JSON)")), (() => { const a = el("textarea", { rows: 3, class: "wf-code", oninput: () => trying.input = a.value }); a.value = trying.input; return a; })()),
                ...tasks.map(n => el("label", { class: "wf-field" }, el("span", {}, (n.input?.title || t("Ask someone")) + " →"), el("select", { onchange: e => trying.answers[n.id] = e.target.value }, choices(n).map(c => el("option", { value: c, selected: trying.answers[n.id] === c }, c === "expired" ? t("too late") : c))))),
                el("button", { type: "button", class: "main", onclick: run(async () => {
                    const now = designer.get(); if (!now.steps.nodes.length) throw new Error(t("Add a step first."));
                    const input = form.length ? values : type ? null : parse(trying.input); if (!type && !form.length && !input) throw new Error(t("The content is not valid JSON."));
                    const r = await host.api("POST", "workflows/try", { workflow: { ...trim(now), steps: JSON.stringify(now.steps) }, recordId: type ? trying.record : null, input, answers: Object.fromEntries(Object.entries(trying.answers).filter(([k]) => tasks.some(n => n.id === k))) });
                    out.replaceChildren(el("p", { class: r.status === "Failed" ? "wf-bad-text" : "" }, r.status === "Failed" ? phrase(r.error ?? "") : r.ran ? t("All went well. Click a step to see what it received and gave.") : t("The condition was not met, so no step ran.")));
                    designer.setRun({ log: r.log.map(l => ({ ...l, result: phrase(l.result) })) });
                }) }, t("Try"))), out);
    }
    async function drawStart(box) {
        const w = published(record), type = subject(w), values = {}; let chosen = null; const form = toDesign(w.steps).form;
        box.replaceChildren(el("p", { class: "wf-hint" }, t(type ? "Runs the published version for real. Without a record it runs for each record that matches the filter." : "Runs the published version for real, with your rights.")),
            el("div", { class: "wf-try" }, type && recordField(type, v => chosen = v), ...formFields(form, values), el("button", { type: "button", class: "main", onclick: run(async () => {
                const r = await host.api("POST", `workflows/${record.id}/start`, { recordId: chosen, input: values });
                say(r.error ? phrase(r.error) : t("Started"), !!r.error); openDrawer("runs"); if (r.runId) await showRun(r.runId);
            }) }, t("Start now"))));
    }
    async function drawRuns(box) {
        clearTimeout(timer);
        runs = await host.api("GET", `workflows/runs?workflowId=${record.id}&take=100`);
        if (gone || drawer.hidden || drawer.dataset.what !== "runs") return;
        const at = d => new Date(d).toLocaleString(host.language);
        box.replaceChildren(runs.length ? el("table", {}, el("thead", {}, el("tr", {}, ["Time", "Started by", "Status", "Version", ""].map(h => el("th", {}, t(h))))), el("tbody", {}, runs.map(r => el("tr", { class: shownRun?.id === r.id ? "on" : "" },
            el("td", {}, el("button", { type: "button", class: "wf-link", onclick: run(() => showRun(r.id)) }, at(r.at))), el("td", {}, r.triggerType), el("td", {}, el("span", { class: "wf-chip " + BADGE[r.status] }, t(r.status)), r.error && el("small", {}, " " + phrase(r.error))), el("td", {}, String(r.revision)),
            el("td", {}, r.status === "Failed" && el("button", { type: "button", onclick: run(async () => { await host.api("POST", `workflows/runs/${r.id}/retry`); say(t("It continues from where it stopped.")); await drawRuns(box); }) }, t("Continue")), !r.finishedAt && el("button", { type: "button", onclick: run(async () => { if (!await ask(t("End this run? Steps that were done stay done."))) return; await host.api("POST", `workflows/runs/${r.id}/cancel`); await drawRuns(box); }) }, t("End run"))))))) : el("p", { class: "wf-hint" }, t("It has not run yet.")));
        if (runs.some(r => !r.finishedAt)) timer = setTimeout(async () => { try { if (shownRun && !shownRun.finishedAt) await showRun(shownRun.id, true); await drawRuns(box); } catch { /* shown again when opened */ } }, 5000);
    }
    async function showRun(id, quiet = false) {
        const r = await host.api("GET", "workflows/runs/" + id); if (gone) return;
        const first = !shownRun; if (first) keep = { workflow: designer.get(), dirty };
        const same = shownRun?.id === r.id; shownRun = r;
        if (!same) edit({ ...published(record), steps: r.design }, true);
        designer.setRun({ log: r.log.map(l => ({ ...l, result: phrase(l.result) })), waiting: r.waiting }); renderHead();
        if (!quiet && drawer.dataset.what === "runs") for (const row of drawer.querySelectorAll("tbody tr")) row.classList.toggle("on", runs[row.sectionRowIndex]?.id === id);
    }
    let keep = null;
    function closeRun() { const k = keep; shownRun = keep = null; edit(k.workflow); dirty = k.dirty; renderHead(); }

    // ---- opening
    const leave = e => { if (dirty) e.preventDefault(); };
    addEventListener("beforeunload", leave);
    const keys = e => { if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "s" && !shownRun) { e.preventDefault(); saveDraft(); } };
    addEventListener("keydown", keys);
    if (host.file) { edit(host.file.workflow); renderHead(); }
    else if (host.id) { await load(host.id); if (host.run) { openDrawer("runs"); await showRun(host.run); } }
    else {
        const ready = host.template ? (await host.api("GET", "workflows/templates")).find(x => x.key === host.template) : null;
        edit(ready ? { active: true, ...translated(ready.fields), name: t(ready.title) } : { name: "", trigger: "Event", active: true, steps: [] }); renderHead();
    }
    return { destroy() { gone = true; clearTimeout(timer); clearTimeout(checkTimer); removeEventListener("beforeunload", leave); removeEventListener("keydown", keys); designer?.destroy(); root.replaceChildren(); }, reload: w => { host.file.workflow = w; dirty = false; edit(w); renderHead(); } };
}

/** Calls the ERP that served this page, with the cookie of the person who is signed in. */
export async function webApi(method, path, body) {
    const r = await fetch("/api/v1/" + path, { method, headers: body === undefined ? {} : { "Content-Type": "application/json" }, body: body === undefined ? undefined : JSON.stringify(body) });
    const text = await r.text(); let json = null; try { json = text ? JSON.parse(text) : null; } catch { /* not JSON */ }
    if (!r.ok) throw new Error(json?.detail ?? json?.title ?? `${r.status} ${r.statusText}`);
    return json;
}
