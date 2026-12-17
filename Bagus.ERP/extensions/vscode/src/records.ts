import * as vscode from "vscode";
import { Sites, message } from "./sites";

const t = vscode.l10n.t;

/**
 * Records as JSON files: bagus-erp://{site}/{type}/{id}.json. Saving sends the record with its version, so a change made by someone else in the
 * meantime is refused instead of overwritten. Saving {type}/new.json creates a record and opens it under its id.
 */
export class RecordFileSystem implements vscode.FileSystemProvider {
    private readonly emitter = new vscode.EventEmitter<vscode.FileChangeEvent[]>();
    readonly onDidChangeFile = this.emitter.event;
    private readonly drafts = new Map<string, Uint8Array>();

    constructor(private readonly sites: Sites) { }

    static uri(site: string, type: string, id: string) { return vscode.Uri.from({ scheme: "bagus-erp", authority: site, path: `/${type}/${id}.json` }); }

    private parse(uri: vscode.Uri) {
        const m = /^\/([a-z0-9-]+(?:\/[a-z0-9-]+)?)\/([0-9a-f-]{36}|new)\.json$/i.exec(uri.path);
        if (!m) throw vscode.FileSystemError.FileNotFound(uri);
        const site = this.sites.all.find(s => s.id === uri.authority);
        if (!site) throw vscode.FileSystemError.Unavailable(t("The site of this record is no longer connected."));
        return { site, type: m[1], id: m[2] };
    }

    async stat(uri: vscode.Uri): Promise<vscode.FileStat> {
        // A type is a folder, so that saving through the workspace finds the parent of a record.
        if (uri.path === "/" || /^\/[a-z0-9-]+(\/[a-z0-9-]+)?$/i.test(uri.path) && !uri.path.endsWith(".json")) return { type: vscode.FileType.Directory, ctime: 0, mtime: 0, size: 0 };
        this.parse(uri);
        return { type: vscode.FileType.File, ctime: 0, mtime: Date.now(), size: 0 };
    }

    async readFile(uri: vscode.Uri): Promise<Uint8Array> {
        const { site, type, id } = this.parse(uri);
        if (id === "new") return this.drafts.get(uri.toString()) ?? new TextEncoder().encode("{\n}\n");
        try {
            const record = await (await this.sites.client(site)).request("GET", `${type}/${id}`);
            return new TextEncoder().encode(JSON.stringify(record, null, 2) + "\n");
        } catch (e) { throw vscode.FileSystemError.Unavailable(message(e)); }
    }

    async writeFile(uri: vscode.Uri, content: Uint8Array): Promise<void> {
        const { site, type, id } = this.parse(uri);
        let body: any;
        try { body = JSON.parse(new TextDecoder().decode(content)); } catch { throw vscode.FileSystemError.NoPermissions(t("The file is not valid JSON.")); }
        // The server refuses fields it does not know; keep only the fields of the type, so an opened record can be saved as it is.
        const info = (await this.sites.types()).find(x => x.key === type);
        if (info) {
            const keep = (o: any, names: string[]) => Object.fromEntries(Object.entries(o ?? {}).filter(([k]) => names.some(n => n.toLowerCase() === k.toLowerCase())));
            const lines = Array.isArray(body.lines) ? body.lines.map((l: any) => keep(l, [...(info.lineFields as { name: string }[]).map(f => f.name), "id"])) : undefined;
            body = { ...keep(body, [...info.fields.filter(f => !f.readOnly).map(f => f.name), "version", "custom"]), ...(lines ? { lines } : {}) };
        }
        try {
            const client = await this.sites.client(site);
            if (id === "new") {
                const created = await client.request("POST", type, body);
                this.drafts.delete(uri.toString());
                vscode.window.showInformationMessage(t("Created {0}.", created.docNo ?? created.code ?? created.id));
                await vscode.commands.executeCommand("workbench.action.revertAndCloseActiveEditor");
                await vscode.window.showTextDocument(RecordFileSystem.uri(site.id, type, created.id));
                return;
            }
            await client.request("PUT", `${type}/${id}`, body);
            this.emitter.fire([{ type: vscode.FileChangeType.Changed, uri }]);
        } catch (e) { throw vscode.FileSystemError.NoPermissions(message(e)); }
    }

    /** A template with the fields of the type, for a new record. */
    async template(type: string): Promise<vscode.Uri> {
        const site = this.sites.active!;
        const info = (await this.sites.types()).find(x => x.key === type);
        const draft: Record<string, unknown> = {};
        for (const f of info?.fields ?? []) if (!f.readOnly && f.name !== "docNo") draft[f.name] = f.kind === "Decimal" || f.kind === "Integer" ? 0 : f.kind === "Boolean" ? false : f.kind === "Date" ? new Date().toISOString().slice(0, 10) : f.choices?.[0] ?? (f.required ? "" : null);
        if (info?.document) draft.lines = [];
        const uri = RecordFileSystem.uri(site.id, type, "new");
        this.drafts.set(uri.toString(), new TextEncoder().encode(JSON.stringify(draft, null, 2) + "\n"));
        return uri;
    }

    watch(): vscode.Disposable { return new vscode.Disposable(() => { }); }
    readDirectory(): [string, vscode.FileType][] { return []; }
    createDirectory(uri: vscode.Uri) { throw vscode.FileSystemError.NoPermissions(uri); }
    delete(uri: vscode.Uri) { throw vscode.FileSystemError.NoPermissions(t("Records are deactivated or cancelled in the ERP, not deleted.")); }
    rename(uri: vscode.Uri) { throw vscode.FileSystemError.NoPermissions(uri); }
}
