import * as vscode from "vscode";
import { Sites, message } from "./sites";

const t = vscode.l10n.t;
/** Fields the server keeps for itself; a workflow file leaves them out, as `bagus workflow pull` does. */
const SERVER = ["id", "version", "nextRunAt", "ownerId", "draft", "revision", "hookKey", "companyId", "createdAt", "createdBy", "updatedAt", "updatedBy"];

export function toFile(w: Record<string, unknown>): string {
    const out: Record<string, unknown> = {};
    for (const [k, v] of Object.entries(w)) if (!SERVER.includes(k) && v !== null && v !== undefined && !(k === "custom" && typeof v === "object" && Object.keys(v as object).length === 0)) out[k] = v;
    if (typeof out.steps === "string") { try { out.steps = JSON.parse(out.steps); } catch { /* keep the text */ } }
    return JSON.stringify(out, null, 2) + "\n";
}

/**
 * The workflow canvas of the web app inside a webview. It asks the extension for every call to the ERP, so the webview never sees a secret and can
 * reach nothing but the workflow endpoints of the site in use.
 */
function page(webview: vscode.Webview, media: vscode.Uri, host: object): string {
    const nonce = [...crypto.getRandomValues(new Uint8Array(16))].map(b => b.toString(16).padStart(2, "0")).join("");
    const src = (f: string) => webview.asWebviewUri(vscode.Uri.joinPath(media, "workflow", f)).toString();
    return `<!doctype html><html lang="${vscode.env.language}"><head><meta charset="utf-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src ${webview.cspSource} 'unsafe-inline'; script-src 'nonce-${nonce}' ${webview.cspSource}; img-src ${webview.cspSource} data:; font-src ${webview.cspSource};">
<link rel="stylesheet" href="${src("designer.css")}"><style>
html, body { margin: 0; padding: 0; height: 100%; }
body { --mud-palette-background: var(--vscode-editor-background); --mud-palette-surface: var(--vscode-sideBar-background, var(--vscode-editor-background)); --mud-palette-text-primary: var(--vscode-foreground);
  --mud-palette-text-secondary: var(--vscode-descriptionForeground); --mud-palette-lines-default: var(--vscode-panel-border, #8884); --mud-palette-primary: var(--vscode-button-background); --mud-palette-error: var(--vscode-errorForeground);
  font-family: var(--vscode-font-family); font-size: var(--vscode-font-size); color: var(--vscode-foreground); background: var(--vscode-editor-background); }
#page { height: 100vh; }
</style></head><body><div id="page"></div>
<script type="module" nonce="${nonce}">
import { openWorkflow } from "${src("shell.js")}";
const vscode = acquireVsCodeApi(), waiting = new Map(); let next = 0;
const ask = (kind, data) => new Promise((ok, fail) => { const id = ++next; waiting.set(id, { ok, fail }); vscode.postMessage({ id, kind, ...data }); });
addEventListener("message", e => { const m = e.data, w = waiting.get(m.id); if (!w) return; waiting.delete(m.id); m.error ? w.fail(new Error(m.error)) : w.ok(m.result); });
const host = ${JSON.stringify(host)}, root = document.getElementById("page");
try {
  await openWorkflow(root, { ...host, api: (method, path, body) => ask("api", { method, path, body }), confirm: text => ask("confirm", { text }),
    file: host.file ? { workflow: host.file, save: w => ask("save", { workflow: w }) } : undefined, onCreated: id => vscode.postMessage({ kind: "created", id }) });
} catch (e) { root.textContent = e.message; }
</script></body></html>`;
}

/** Only the calls the canvas makes; anything else is refused before it reaches the ERP. */
function allowed(method: string, path: string) {
    return !path.includes("..") && (path === "workflows" || path.startsWith("workflows/") || path.startsWith("workflows?") || method === "GET" && /^[a-z0-9-]+(\/[a-z0-9-]+)?\/lookup(\?|$)/.test(path));
}

async function answer(sites: Sites, webview: vscode.Webview, m: any, save?: (w: any) => Promise<void>) {
    let result: unknown, error: string | undefined;
    try {
        if (m.kind === "api") { if (!allowed(m.method, m.path)) throw new Error(t("The designer may not call {0}.", m.path)); result = await sites.request(m.method, m.path, m.body); }
        else if (m.kind === "confirm") result = (await vscode.window.showWarningMessage(m.text, { modal: true }, t("Yes"))) !== undefined;
        else if (m.kind === "save" && save) { await save(m.workflow); result = {}; }
    } catch (e) { error = message(e); }
    if (m.id) webview.postMessage({ id: m.id, result, error });
}

/** Opens a .workflow.json file on the canvas; saving there writes the file. */
export class WorkflowEditor implements vscode.CustomTextEditorProvider {
    constructor(private readonly sites: Sites, private readonly media: vscode.Uri) { }

    async resolveCustomTextEditor(document: vscode.TextDocument, panel: vscode.WebviewPanel) {
        panel.webview.options = { enableScripts: true, localResourceRoots: [this.media] };
        let workflow: any;
        try { workflow = document.getText().trim() ? JSON.parse(document.getText()) : {}; } catch (e) { panel.webview.html = `<p>${t("The file is not valid JSON: {0}", message(e))}</p>`; return; }
        if (!workflow.code) { const name = document.uri.path.split("/").pop()!.replace(/\.workflow\.json$/, ""); Object.assign(workflow, { code: name, name, trigger: "Manual", active: true, steps: [] }, workflow); }
        if (!this.sites.active) { panel.webview.html = `<p style="padding:1em">${t("Connect a site first: Bagus ERP: Add site. The canvas needs the record types, functions and connections of a site.")}</p>`; return; }
        panel.webview.html = page(panel.webview, this.media, { file: workflow, language: vscode.env.language, origin: this.sites.active.url });
        panel.webview.onDidReceiveMessage(m => answer(this.sites, panel.webview, m, async w => {
            const edit = new vscode.WorkspaceEdit();
            edit.replace(document.uri, new vscode.Range(0, 0, document.lineCount, 0), toFile({ ...workflow, ...w }));
            await vscode.workspace.applyEdit(edit);
            await document.save();
        }));
    }
}

/** A workflow of the site itself, saved and published there. */
export function openSiteWorkflow(sites: Sites, media: vscode.Uri, id?: string, title?: string) {
    const panel = vscode.window.createWebviewPanel("bagus.siteWorkflow", title ?? t("New workflow"), vscode.ViewColumn.Active, { enableScripts: true, retainContextWhenHidden: true, localResourceRoots: [media] });
    panel.iconPath = vscode.Uri.joinPath(media, "activity.svg");
    panel.webview.html = page(panel.webview, media, { id, language: vscode.env.language, origin: sites.active?.url });
    panel.webview.onDidReceiveMessage(m => { if (m.kind === "created") { panel.title = t("Workflow"); return; } return answer(sites, panel.webview, m); });
    return panel;
}

/** Sends a workflow file to the site in use, as `bagus workflow push` does. */
export async function pushWorkflow(sites: Sites, uri: vscode.Uri) {
    const doc = await vscode.workspace.openTextDocument(uri);
    if (doc.isDirty) await doc.save();
    const w = JSON.parse(doc.getText());
    if (!w.code) throw new Error(t("A workflow file needs a \"code\"."));
    const body = { ...w, steps: typeof w.steps === "string" ? w.steps : JSON.stringify(w.steps ?? []) };
    const known = (await sites.request("GET", "workflows?take=50&f.code=" + encodeURIComponent("=" + w.code))).items.find((x: any) => x.code === w.code);
    const saved = known ? await sites.request("PUT", "workflows/" + known.id, body) : await sites.request("POST", "workflows", body);
    return { saved, created: !known };
}

/** Saves the workflows of the site in use as files in a folder, as `bagus workflow pull` does. */
export async function pullWorkflows(sites: Sites, folder: vscode.Uri) {
    let cursor: string | undefined, count = 0;
    do {
        const page = await sites.request("GET", "workflows?take=200" + (cursor ? "&cursor=" + cursor : ""));
        for (const item of page.items) {
            const full = await sites.request("GET", "workflows/" + item.id);
            const name = String(full.code).replace(/[<>:"/\\|?*\x00-\x1f]/g, "_") + ".workflow.json";
            await vscode.workspace.fs.writeFile(vscode.Uri.joinPath(folder, name), new TextEncoder().encode(toFile(full)));
            count++;
        }
        cursor = page.nextCursor;
    } while (cursor);
    return count;
}
