import * as vscode from "vscode";
import { Sites, guard, message } from "./sites";
import { SiteTree, DataTree, ExtensionTree, EventTree, PluginTree, Item } from "./trees";
import { RecordFileSystem } from "./records";
import { WorkflowEditor, openSiteWorkflow, pushWorkflow, pullWorkflows } from "./designer";
import { DevServer, runStep, debugPlugin, findProject, terminal, newCommand, TEMPLATES, ITEMS, LANGUAGES } from "./dev";
import { registerRules, registerCompletion } from "./rules";
import { sdkCode, CODE_LANGUAGES } from "./code";

const t = vscode.l10n.t;

/** What tests use to drive the extension without dialogs. */
export interface BagusApi { sites: Sites; records: RecordFileSystem; trees: { site: SiteTree; data: DataTree; extensions: ExtensionTree; events: EventTree; plugins: PluginTree } }

export function activate(context: vscode.ExtensionContext): BagusApi {
    const sites = new Sites(context), media = vscode.Uri.joinPath(context.extensionUri, "media");
    const records = new RecordFileSystem(sites), dev = new DevServer();
    const trees = { site: new SiteTree(sites), data: new DataTree(sites), extensions: new ExtensionTree(sites), events: new EventTree(sites), plugins: new PluginTree(sites) };
    const command = (id: string, run: (...args: any[]) => unknown) => context.subscriptions.push(vscode.commands.registerCommand(id, (...a) => guard(async () => run(...a))));

    context.subscriptions.push(
        dev,
        vscode.window.registerTreeDataProvider("bagusSites", trees.site),
        vscode.window.registerTreeDataProvider("bagusData", trees.data),
        vscode.window.registerTreeDataProvider("bagusExtensions", trees.extensions),
        vscode.window.registerTreeDataProvider("bagusEvents", trees.events),
        vscode.window.registerTreeDataProvider("bagusPlugins", trees.plugins),
        vscode.workspace.registerFileSystemProvider("bagus-erp", records, { isCaseSensitive: true }),
        vscode.window.registerCustomEditorProvider("bagus.workflowDesigner", new WorkflowEditor(sites, media), { webviewOptions: { retainContextWhenHidden: true } }));
    registerRules(context);
    registerCompletion(context, sites);

    // Status bar: the site in use and its health.
    const status = vscode.window.createStatusBarItem(vscode.StatusBarAlignment.Left, 20);
    status.command = "bagus.useSite"; context.subscriptions.push(status);
    const showStatus = async () => {
        const s = sites.active;
        if (!s) { status.hide(); return; }
        status.text = `$(server-environment) ${s.name}`; status.tooltip = s.url; status.backgroundColor = undefined; status.show();
        try {
            const h = (await sites.request("GET", "development/site")).health;
            if (h.deadLetters > 0 || h.failedWorkflows > 0) { status.text += ` $(warning) ${h.deadLetters + h.failedWorkflows}`; status.backgroundColor = new vscode.ThemeColor("statusBarItem.warningBackground"); status.tooltip = t("{0} events waiting, {1} failed, {2} failed workflows today", h.pending, h.deadLetters, h.failedWorkflows); }
        } catch { /* no right to see the health: the name is enough */ }
    };
    sites.onDidChange(showStatus); showStatus();
    const refreshTimer = () => { const s = vscode.workspace.getConfiguration("bagus").get<number>("refreshSeconds", 15); return s > 0 ? setInterval(() => { trees.events.refresh(); showStatus(); }, s * 1000) : undefined; };
    let timer = refreshTimer();
    context.subscriptions.push({ dispose: () => clearInterval(timer) }, vscode.workspace.onDidChangeConfiguration(e => { if (e.affectsConfiguration("bagus.refreshSeconds")) { clearInterval(timer); timer = refreshTimer(); } }));

    const project = async () => vscode.commands.executeCommand("setContext", "bagus.project", !!(await findProject()));
    project(); context.subscriptions.push(vscode.workspace.onDidCreateFiles(project), vscode.workspace.onDidDeleteFiles(project));

    // ---- sites
    command("bagus.addSite", async () => {
        const url = await vscode.window.showInputBox({ title: t("Add site (1/4)"), prompt: t("Address of the ERP"), value: "http://localhost:5080", ignoreFocusOut: true, validateInput: v => /^https?:\/\/\S+$/.test(v) ? undefined : t("Write an address that starts with http:// or https://") });
        if (!url) return;
        const auth = await vscode.window.showQuickPick([{ label: t("API client"), description: t("Recommended: a client with its own role, made under Users and roles"), value: "client" as const }, { label: t("User name and password"), description: t("For a local ERP with sample data"), value: "password" as const }], { title: t("Add site (2/4)"), ignoreFocusOut: true });
        if (!auth) return;
        const user = await vscode.window.showInputBox({ title: t("Add site (3/4)"), prompt: auth.value === "client" ? t("Client id") : t("User name"), value: auth.value === "password" ? "admin" : "", ignoreFocusOut: true });
        if (!user) return;
        const secret = await vscode.window.showInputBox({ title: t("Add site (4/4)"), prompt: auth.value === "client" ? t("Client secret") : t("Password"), password: true, ignoreFocusOut: true });
        if (!secret) return;
        const name = new URL(url).host;
        const site = await vscode.window.withProgress({ location: vscode.ProgressLocation.Notification, title: t("Connecting to {0}…", name) }, () => sites.add({ name, url, auth: auth.value, user }, secret));
        vscode.window.showInformationMessage(t("Connected to {0}.", site.name));
    });
    command("bagus.removeSite", async (i?: Item) => {
        const s = i?.data?.id ? i.data : await pickSite(sites); if (!s) return;
        if (await vscode.window.showWarningMessage(t("Remove {0}? Its secret is deleted from this computer.", s.name), { modal: true }, t("Remove"))) await sites.remove(s.id);
    });
    command("bagus.useSite", async (i?: Item) => { const s = i?.data?.id ? i.data : await pickSite(sites); if (s) await sites.use(s.id); });
    command("bagus.refresh", () => sites.refresh());
    command("bagus.openSite", (i?: Item) => vscode.env.openExternal(vscode.Uri.parse(i?.data?.url ?? sites.active?.url ?? "")));
    command("bagus.openInBrowser", (i: Item) => {
        const d = i.data, base = sites.active!.url;
        const path = d.record ? `/${d.type.document ? "d" : "m"}/${d.type.key}/${d.record.id}` : d.type ? `/${d.type.document ? "d" : "m"}/${d.type.key}` : d.href;
        return vscode.env.openExternal(vscode.Uri.parse(base + path));
    });

    // ---- data
    command("bagus.searchRecords", async (i?: Item) => {
        const type = i?.data?.type ?? await pickType(sites); if (!type) return;
        const search = await vscode.window.showInputBox({ title: t("Search {0}", type.title), prompt: t("Number, code or name") });
        if (search === undefined) return;
        const page = await sites.request("GET", `${type.key}?take=50&search=${encodeURIComponent(search)}`);
        const pick = await vscode.window.showQuickPick(page.items.map((r: any) => ({ label: String(r.docNo ?? r.code ?? r.name ?? r.id), description: [r.name, r.status, r.date].filter(Boolean).join(" · "), r })), { title: t("Search {0}", type.title), matchOnDescription: true });
        if (pick) await vscode.window.showTextDocument(RecordFileSystem.uri(sites.active!.id, type.key, (pick as any).r.id));
    });
    command("bagus.newRecord", async (i?: Item) => { const type = i?.data?.type ?? await pickType(sites); if (type) await vscode.window.showTextDocument(await records.template(type.key)); });
    command("bagus.copyCode", async (i: Item) => {
        const language = await vscode.window.showQuickPick(LANGUAGES, { title: t("Copy as SDK code") }); if (!language) return;
        const code = sdkCode(language, i.data.type, sites.active!.url, i.data.record?.id);
        await vscode.env.clipboard.writeText(code);
        await vscode.window.showTextDocument(await vscode.workspace.openTextDocument({ language: CODE_LANGUAGES[language], content: code }));
    });
    command("bagus.apiConsole", async () => {
        const line = await vscode.window.showInputBox({ title: t("API console"), prompt: t("Method and path below /api/v1, for example GET partners?take=5"), value: "GET meta/me" });
        if (!line) return;
        const [method, path] = line.trim().split(/\s+/, 2);
        let body: unknown;
        if (!["GET", "DELETE"].includes(method.toUpperCase())) { const text = await vscode.window.showInputBox({ title: t("API console"), prompt: t("JSON body"), value: "{}" }); if (text === undefined) return; body = JSON.parse(text); }
        const result = await sites.request(method.toUpperCase(), path, body);
        await vscode.window.showTextDocument(await vscode.workspace.openTextDocument({ language: "json", content: JSON.stringify(result ?? null, null, 2) }), { preview: true });
    });

    // ---- functions and workflows
    command("bagus.runFunction", async (i?: Item) => {
        const fns: any[] = await sites.request("GET", "functions");
        const fn = i?.data?.key ? fns.find(f => f.key === i.data.key) : (await vscode.window.showQuickPick(fns.map(f => ({ label: f.key, description: f.title, detail: f.description, f }))))?.f;
        if (!fn) return;
        const example = Object.fromEntries(Object.entries(fn.input?.properties ?? {}).map(([k, v]: [string, any]) => [k, v.type === "number" || v.type?.includes?.("number") ? 0 : v.type === "boolean" ? false : ""]));
        const text = await vscode.window.showInputBox({ title: t("Run {0}", fn.title), prompt: t("Input as JSON") + (fn.readOnly ? "" : " · " + t("This function changes data.")), value: JSON.stringify(example), ignoreFocusOut: true });
        if (text === undefined) return;
        const result = await sites.request("POST", "functions/" + encodeURIComponent(fn.key), JSON.parse(text));
        await vscode.window.showTextDocument(await vscode.workspace.openTextDocument({ language: "json", content: JSON.stringify(result ?? null, null, 2) }), { preview: true, viewColumn: vscode.ViewColumn.Beside });
    });
    command("bagus.openWorkflow", (i: Item) => openSiteWorkflow(sites, media, i.data.key, i.data.title));
    command("bagus.newWorkflow", () => openSiteWorkflow(sites, media));
    command("bagus.designWorkflow", async (uri?: vscode.Uri) => {
        const target = uri ?? vscode.window.activeTextEditor?.document.uri;
        if (!target || !target.path.endsWith(".workflow.json")) throw new Error(t("Open a .workflow.json file first."));
        await vscode.commands.executeCommand("vscode.openWith", target, "bagus.workflowDesigner");
    });
    command("bagus.pushWorkflow", async (uri?: vscode.Uri) => {
        const target = uri ?? vscode.window.activeTextEditor?.document.uri; if (!target) return;
        const r = await pushWorkflow(sites, target);
        vscode.window.showInformationMessage(r.created ? t("{0} was created on {1}. It runs once it is published.", r.saved.code, sites.active!.name) : t("{0} was updated on {1}.", r.saved.code, sites.active!.name));
        trees.extensions.refresh();
    });
    command("bagus.pullWorkflows", async () => {
        const folder = await vscode.window.showOpenDialog({ canSelectFiles: false, canSelectFolders: true, title: t("Folder for the workflow files") });
        if (!folder) return;
        const n = await pullWorkflows(sites, folder[0]);
        vscode.window.showInformationMessage(t("{0} workflows saved.", n));
    });

    // ---- events and plugins
    command("bagus.showEvent", async (i: Item) => {
        const e = i.data; let payload: unknown = e.payload; try { payload = JSON.parse(e.payload); } catch { /* text */ }
        await vscode.window.showTextDocument(await vscode.workspace.openTextDocument({ language: "json", content: JSON.stringify({ type: e.type, status: e.status, attempts: e.attempts, error: e.error, occurredAt: e.occurredAt, payload }, null, 2) }), { preview: true });
    });
    command("bagus.retryEvent", async (i: Item) => {
        if (!await vscode.window.showWarningMessage(t("Deliver {0} again? Handlers that already ran for it run again.", i.data.type), { modal: true }, t("Deliver again"))) return;
        await sites.request("POST", `development/events/${i.data.id}/retry`); trees.events.refresh();
    });
    command("bagus.rollbackPlugin", async (i: Item) => {
        if (!await vscode.window.showWarningMessage(t("Put the previous version of {0} back at the next start?", i.data.name), { modal: true }, t("Roll back"))) return;
        await sites.request("POST", `plugins/${encodeURIComponent(i.data.name)}/rollback`); trees.plugins.refresh();
    });
    command("bagus.removePlugin", async (i: Item) => {
        if (!await vscode.window.showWarningMessage(t("Take {0} out at the next start? Its tables and data stay.", i.data.name), { modal: true }, t("Remove"))) return;
        await sites.request("DELETE", `plugins/${encodeURIComponent(i.data.name)}`); trees.plugins.refresh();
    });
    command("bagus.restartSite", async () => {
        if (!await vscode.window.showWarningMessage(t("Restart {0}? People who are working are disconnected for a moment.", sites.active?.name ?? ""), { modal: true }, t("Restart"))) return;
        await sites.request("POST", "plugins/restart"); vscode.window.showInformationMessage(t("The site restarts."));
    });

    // ---- projects
    command("bagus.newProject", async () => {
        const tpl = await vscode.window.showQuickPick(TEMPLATES.map(([key, text]) => ({ label: key, description: t(text) })), { title: t("New project (1/4)") }); if (!tpl) return;
        const language = tpl.label === "plugin" || tpl.label === "host" ? "C#" : await vscode.window.showQuickPick(LANGUAGES, { title: t("New project (2/4)"), placeHolder: t("Programming language") }); if (!language) return;
        const name = await vscode.window.showInputBox({ title: t("New project (3/4)"), prompt: t("Name, letters and digits"), validateInput: v => /^[A-Za-z][A-Za-z0-9.]*$/.test(v) ? undefined : t("Use letters and digits, and start with a letter.") }); if (!name) return;
        const parent = await vscode.window.showOpenDialog({ canSelectFiles: false, canSelectFolders: true, title: t("New project (4/4): folder to create it in") }); if (!parent) return;
        terminal(t("New project"), newCommand(tpl.label, name, language), parent[0]);
        const open = await vscode.window.showInformationMessage(t("When the terminal is done, open {0}.", name), t("Open folder"));
        if (open) await vscode.commands.executeCommand("vscode.openFolder", vscode.Uri.joinPath(parent[0], name), { forceNewWindow: false });
    });
    command("bagus.newItem", async () => {
        const p = await findProject(); if (!p) throw new Error(t("This workspace has no bagus.json. Create a project with Bagus ERP: New project."));
        const item = await vscode.window.showQuickPick(ITEMS.map(([key, text]) => ({ label: key, description: t(text) })), { title: t("New item") }); if (!item) return;
        const name = await vscode.window.showInputBox({ prompt: t("Name, letters and digits"), validateInput: v => /^[A-Za-z][A-Za-z0-9]*$/.test(v) ? undefined : t("Use letters and digits, and start with a letter.") }); if (!name) return;
        terminal(t("New item"), newCommand(item.label, name, p.language), p.folder);
    });
    command("bagus.build", () => runStep(sites, "build"));
    command("bagus.test", () => runStep(sites, "test"));
    command("bagus.dev", async () => { const p = await findProject(); if (!p) throw new Error(t("This workspace has no bagus.json. Create a project with Bagus ERP: New project.")); await vscode.window.withProgress({ location: vscode.ProgressLocation.Notification, title: t("Starting the local ERP…") }, () => dev.start(p)); vscode.env.openExternal(vscode.Uri.parse(vscode.workspace.getConfiguration("bagus").get("devUrl", "http://localhost:5080"))); });
    command("bagus.debug", () => debugPlugin(dev));
    command("bagus.stopDev", () => dev.stop());
    command("bagus.deploy", async () => {
        const p = await findProject();
        if (p?.plugin && !await vscode.window.showWarningMessage(t("Build {0} and send it to {1}? A plugin runs with full trust there and becomes active after a restart.", p.plugin, sites.active?.name ?? ""), { modal: true }, t("Deploy"))) return;
        await runStep(sites, "deploy");
    });

    return { sites, records, trees };
}

async function pickSite(sites: Sites) {
    const s = await vscode.window.showQuickPick(sites.all.map(x => ({ label: x.name, description: x.url, x })), { title: vscode.l10n.t("Site") });
    return s?.x;
}
async function pickType(sites: Sites) {
    const s = await vscode.window.showQuickPick((await sites.types()).map(x => ({ label: x.title, description: x.key, x })), { title: vscode.l10n.t("Record type"), matchOnDescription: true });
    return s?.x;
}

export function deactivate() { }
export { message };
