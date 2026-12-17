import * as vscode from "vscode";
// The public JavaScript SDK, bundled into the extension.
import { BagusClient, BagusError } from "../../../sdk/js/index.js";

export { BagusError };

/** A connected installation. The secret is kept in the editor's secret storage, never in settings. */
export interface Site { id: string; name: string; url: string; auth: "client" | "password"; user: string }

export interface FieldInfo { name: string; label: string; type: string; required: boolean; readOnly: boolean; ref?: string; choices?: string[] }
export interface TypeInfo { key: string; title: string; module: string; document: boolean; fields: FieldInfo[]; lines: FieldInfo[] }

/** Keeps the sites, the one in use and a client for it. Everything else asks this class for a client. */
export class Sites {
    private readonly changed = new vscode.EventEmitter<void>();
    readonly onDidChange = this.changed.event;
    private clients = new Map<string, BagusClient>();
    private typeCache = new Map<string, Promise<TypeInfo[]>>();

    constructor(private readonly context: vscode.ExtensionContext) { }

    get all(): Site[] { return this.context.globalState.get<Site[]>("bagus.sites", []); }
    get active(): Site | undefined { const id = this.context.globalState.get<string>("bagus.active"); return this.all.find(s => s.id === id) ?? this.all[0]; }

    async add(site: Omit<Site, "id">, secret: string): Promise<Site> {
        const url = site.url.trim().replace(/\/+$/, "");
        const parsed = new URL(url);
        if (parsed.protocol !== "https:" && !["localhost", "127.0.0.1", "[::1]"].includes(parsed.hostname))
            throw new Error(vscode.l10n.t("Use https for a site that is not on this computer. The secret would otherwise travel readable."));
        const full: Site = { ...site, url, id: Date.now().toString(36) + Math.random().toString(36).slice(2, 6) };
        const client = this.make(full, secret);
        await client.request("GET", "meta/me"); // wrong address or secret shows here, before anything is stored
        await this.context.secrets.store(this.secretKey(full.id), secret);
        await this.context.globalState.update("bagus.sites", [...this.all, full]);
        await this.use(full.id);
        return full;
    }

    async remove(id: string) {
        await this.context.secrets.delete(this.secretKey(id));
        this.clients.delete(id); this.typeCache.delete(id);
        await this.context.globalState.update("bagus.sites", this.all.filter(s => s.id !== id));
        if (this.context.globalState.get("bagus.active") === id) await this.context.globalState.update("bagus.active", undefined);
        this.changed.fire();
    }

    async use(id: string) { await this.context.globalState.update("bagus.active", id); this.changed.fire(); }
    refresh() { this.typeCache.clear(); this.changed.fire(); }

    /** The client of the site in use. Throws a message for people when there is none. */
    async client(site = this.active): Promise<BagusClient> {
        if (!site) throw new Error(vscode.l10n.t("Connect a site first: Bagus ERP: Add site."));
        let c = this.clients.get(site.id);
        if (!c) {
            const secret = await this.context.secrets.get(this.secretKey(site.id));
            if (!secret) throw new Error(vscode.l10n.t("The secret of {0} is missing. Remove the site and add it again.", site.name));
            c = this.make(site, secret);
            this.clients.set(site.id, c);
        }
        return c;
    }

    /** The current secret of a site, for programs that this extension starts. */
    secret(site: Site) { return this.context.secrets.get(this.secretKey(site.id)); }

    async request<T = any>(method: string, path: string, body?: unknown): Promise<T> { return (await this.client()).request(method, path, body as object | undefined); }

    types(): Promise<TypeInfo[]> {
        const site = this.active; if (!site) return Promise.resolve([]);
        let p = this.typeCache.get(site.id);
        if (!p) { p = this.request<TypeInfo[]>("GET", "meta/types"); this.typeCache.set(site.id, p); p.catch(() => this.typeCache.delete(site.id)); }
        return p;
    }

    private make(site: Site, secret: string) {
        // Texts from the ERP, such as those of the workflow canvas, come in the language of the editor.
        const language = vscode.env.language;
        const localFetch: typeof fetch = (input, init) => fetch(input, { ...init, headers: { ...(init?.headers as Record<string, string> | undefined), "Accept-Language": language } });
        const common = { baseUrl: site.url, maxRetries: 1, fetch: localFetch };
        return new BagusClient(site.auth === "client" ? { ...common, clientId: site.user, clientSecret: secret } : { ...common, userName: site.user, password: secret });
    }
    private secretKey(id: string) { return "bagus.site." + id; }
}

/** A message for people from any error, without stack traces. */
export function message(e: unknown): string {
    if (e instanceof BagusError) return `${e.message}${e.status ? ` (${e.status})` : ""}`;
    if (e instanceof Error) return e.message;
    return String(e);
}

export async function guard<T>(work: () => Promise<T>): Promise<T | undefined> {
    try { return await work(); } catch (e) { vscode.window.showErrorMessage(message(e)); return undefined; }
}
