import * as vscode from "vscode";
import { spawn, ChildProcess } from "node:child_process";
import { Sites } from "./sites";

const t = vscode.l10n.t;

export interface Project { folder: vscode.Uri; language: string; kind: string; plugin?: string; build?: string; test?: string; run?: string; deploy?: string; setup?: string }

/** The bagus.json of the workspace, nearest to the active file. */
export async function findProject(): Promise<Project | undefined> {
    const files = await vscode.workspace.findFiles("**/bagus.json", "**/{node_modules,bin,obj,.bagus}/**", 20);
    if (files.length === 0) return undefined;
    const active = vscode.window.activeTextEditor?.document.uri.fsPath ?? "";
    const best = files.sort((a, b) => (active.startsWith(b.fsPath.slice(0, -10)) ? 1 : 0) - (active.startsWith(a.fsPath.slice(0, -10)) ? 1 : 0) || a.fsPath.length - b.fsPath.length)[0];
    const json = JSON.parse(new TextDecoder().decode(await vscode.workspace.fs.readFile(best)));
    return { ...json, folder: vscode.Uri.joinPath(best, "..") };
}

const cli = () => vscode.workspace.getConfiguration("bagus").get<string>("cli", "bagus");

/** The connected site as environment variables, the way the CLI and the SDKs read it. */
async function siteEnvironment(sites: Sites): Promise<Record<string, string>> {
    const s = sites.active; if (!s) return {};
    const secret = await sites.secret(s) ?? "";
    return s.auth === "client" ? { BAGUS_URL: s.url, BAGUS_CLIENT_ID: s.user, BAGUS_CLIENT_SECRET: secret } : { BAGUS_URL: s.url, BAGUS_USER: s.user, BAGUS_PASSWORD: secret };
}

/** Runs a step of bagus.json as a task, so errors of the compiler show in Problems. */
export async function runStep(sites: Sites, step: "build" | "test" | "run" | "deploy") {
    const p = await findProject();
    if (!p) throw new Error(t("This workspace has no bagus.json. Create a project with Bagus ERP: New project."));
    const line = p[step];
    if (!line) throw new Error(t("bagus.json has no \"{0}\" command.", step));
    const command = line.replace(/^bagus\b/, cli());
    const env = step === "run" || step === "deploy" ? await siteEnvironment(sites) : {};
    const task = new vscode.Task({ type: "bagus", step }, vscode.TaskScope.Workspace, t(step === "build" ? "Build" : step === "test" ? "Test" : step === "run" ? "Run" : "Deploy"), "bagus",
        new vscode.ShellExecution(p.setup && step === "build" ? `${p.setup} && ${command}` : command, { cwd: p.folder.fsPath, env }), p.language === "C#" ? ["$msCompile"] : []);
    task.group = step === "build" ? vscode.TaskGroup.Build : step === "test" ? vscode.TaskGroup.Test : undefined;
    return vscode.tasks.executeTask(task);
}

/** Templates of `bagus new`; the CLI lists the same. */
export const TEMPLATES: [string, string][] = [
    ["plugin", "Plugin: record types, rules, pages and functions inside the ERP"], ["web", "Web app that uses the ERP through the SDK"], ["job", "Job that runs on a schedule, for example a nightly import"],
    ["worker", "Background service"], ["webhook", "Receiver of webhooks from the ERP"], ["integration", "Service that keeps another system in step"], ["host", "Own ERP host with selected modules"]];
export const ITEMS: [string, string][] = [["type", "Record type"], ["function", "Function"], ["handler", "Document handler"], ["webpart", "Web part"], ["page", "Page"], ["workflow", "Workflow file"]];
export const LANGUAGES = ["C#", "TypeScript", "Python", "Go", "Java"];

export function terminal(name: string, command: string, cwd: vscode.Uri, env: Record<string, string> = {}) {
    const term = vscode.window.createTerminal({ name, cwd, env });
    term.show();
    term.sendText(command);
    return term;
}

const quote = (s: string) => /^[\w./:@-]+$/.test(s) ? s : `"${s.replace(/"/g, '\\"')}"`;
export const newCommand = (template: string, name: string, language?: string) => [cli(), "new", template, quote(name), ...(language && language !== "C#" ? ["--language", quote(language)] : [])].join(" ");

/**
 * A local ERP with sample data and the plugin of this workspace, started by `bagus dev`. Its output goes to a terminal; the debugger attaches to the
 * process id the ERP writes when it is ready.
 */
export class DevServer implements vscode.Disposable {
    private process?: ChildProcess;
    private readonly writer = new vscode.EventEmitter<string>();
    private term?: vscode.Terminal;
    private pid?: number;
    private waiters: ((pid: number) => void)[] = [];

    get running() { return this.process !== undefined; }

    async start(project: Project): Promise<number> {
        if (this.pid && this.process) return this.pid;
        this.stop();
        const url = vscode.workspace.getConfiguration("bagus").get<string>("devUrl", "http://localhost:5080");
        this.term = vscode.window.createTerminal({ name: t("Bagus ERP (local)"), pty: { onDidWrite: this.writer.event, open: () => { }, close: () => this.stop() } });
        this.term.show(true);
        const child = spawn(cli(), ["dev", "--url", url], { cwd: project.folder.fsPath, shell: /\.(cmd|bat)$/i.test(cli()), env: { ...process.env, DOTNET_CLI_UI_LANGUAGE: "en" } });
        this.process = child;
        let rest = "";
        const read = (chunk: Buffer) => {
            const text = rest + chunk.toString("utf8"), lines = text.split(/\r?\n/); rest = lines.pop() ?? "";
            for (const l of lines) {
                this.writer.fire(l + "\r\n");
                const m = /is ready, process (\d+)/.exec(l);
                if (m) { this.pid = Number(m[1]); this.waiters.splice(0).forEach(w => w(this.pid!)); }
            }
        };
        child.stdout?.on("data", read); child.stderr?.on("data", read);
        child.on("exit", code => { this.writer.fire(t("Stopped ({0}).", code ?? "")+ "\r\n"); this.process = undefined; this.pid = undefined; });
        child.on("error", e => { this.writer.fire(e.message + "\r\n"); vscode.window.showErrorMessage(t("{0} could not be started: {1}. Install it with: dotnet tool install -g BagusErp.Cli", cli(), e.message)); });
        return new Promise((ok, fail) => {
            const timer = setTimeout(() => fail(new Error(t("The local ERP did not start within 5 minutes. See its terminal."))), 300_000);
            this.waiters.push(pid => { clearTimeout(timer); ok(pid); });
            child.on("exit", () => { clearTimeout(timer); fail(new Error(t("The local ERP stopped. See its terminal."))); });
        });
    }

    stop() {
        if (this.process?.pid) {
            if (process.platform === "win32") spawn("taskkill", ["/pid", String(this.process.pid), "/t", "/f"]); else this.process.kill("SIGINT");
        }
        this.process = undefined; this.pid = undefined;
    }

    dispose() { this.stop(); this.term?.dispose(); this.writer.dispose(); }
}

/** Starts the local ERP when needed and attaches the .NET debugger, so breakpoints in the plugin are hit. */
export async function debugPlugin(dev: DevServer) {
    const project = await findProject();
    if (!project?.plugin) throw new Error(t("Debugging needs a plugin project: a bagus.json with \"plugin\"."));
    if (!vscode.extensions.getExtension("ms-dotnettools.csharp")) throw new Error(t("Debugging .NET needs the C# extension (ms-dotnettools.csharp)."));
    const pid = await vscode.window.withProgress({ location: vscode.ProgressLocation.Notification, title: t("Starting the local ERP with {0}…", project.plugin) }, () => dev.start(project));
    const folder = vscode.workspace.getWorkspaceFolder(project.folder);
    return vscode.debug.startDebugging(folder, { type: "coreclr", request: "attach", name: t("Bagus ERP plugin"), processId: String(pid), justMyCode: true });
}
