import * as vscode from "vscode";
import { Sites, Site, TypeInfo, message } from "./sites";

const t = vscode.l10n.t;

export class Item extends vscode.TreeItem {
    constructor(label: string, state = vscode.TreeItemCollapsibleState.None, public readonly data: any = {}, public readonly load?: () => Promise<Item[]>) { super(label, state); }
}

function info(label: string, value: unknown, icon?: string, tooltip?: string) {
    const i = new Item(label); i.description = String(value ?? ""); if (icon) i.iconPath = new vscode.ThemeIcon(icon); i.tooltip = tooltip; return i;
}
/** Permissions may contain * as a wildcard, as in roles. */
export function can(permissions: string[], wanted: string) {
    return permissions.some(p => p === "*" || p === wanted || p.endsWith("*") && wanted.startsWith(p.slice(0, -1)));
}
function failure(e: unknown) { const i = new Item(message(e)); i.iconPath = new vscode.ThemeIcon("warning"); return i; }

/** Shared behaviour: children come from the item's own loader; errors become an item instead of a pop-up. */
abstract class Tree implements vscode.TreeDataProvider<Item> {
    protected readonly changed = new vscode.EventEmitter<Item | undefined>();
    readonly onDidChangeTreeData = this.changed.event;
    constructor(protected readonly sites: Sites) { sites.onDidChange(() => this.refresh()); }
    refresh(item?: Item) { this.changed.fire(item); }
    getTreeItem(i: Item) { return i; }
    async getChildren(i?: Item): Promise<Item[]> {
        try { return i ? await i.load?.() ?? [] : this.sites.active ? await this.roots() : []; }
        catch (e) { return [failure(e)]; }
    }
    protected abstract roots(): Promise<Item[]>;
}

export class SiteTree extends Tree {
    protected async roots() { return this.sites.all.map(s => this.site(s)); }
    async getChildren(i?: Item) { if (!i) return this.roots(); return super.getChildren(i); }

    private site(s: Site) {
        const active = s.id === this.sites.active?.id;
        const i = new Item(s.name, active ? vscode.TreeItemCollapsibleState.Expanded : vscode.TreeItemCollapsibleState.Collapsed, s, () => this.details(s));
        i.description = (active ? "● " : "") + s.url; i.contextValue = active ? "site-active" : "site"; i.iconPath = new vscode.ThemeIcon("server-environment");
        i.tooltip = `${s.url}\n${s.auth === "client" ? t("API client {0}", s.user) : t("User {0}", s.user)}`;
        if (!active) i.command = { command: "bagus.useSite", title: t("Use this site"), arguments: [i] };
        return i;
    }

    private async details(s: Site): Promise<Item[]> {
        const c = await this.sites.client(s);
        const me = await c.request("GET", "meta/me");
        const rows = [info(t("Signed in as"), me.displayName || me.userName, "account")];
        if (!can(me.permissions, "platform.development.read")) return [...rows, info(t("Site details need the permission platform.development.read."), "", "lock")];
        const site = await c.request("GET", "development/site"), h = site.health;
        const healthy = h.deadLetters === 0 && h.failedWorkflows === 0 && h.oldestPendingSeconds < 300;
        rows.push(info(t("Version"), site.version, "tag"), info(t("Company"), site.company, "organization"), info(t("Environment"), `${site.environment} · ${site.database}${site.cache ? " · cache" : ""}`, "gear"),
            info(t("Health"), healthy ? t("Good") : t("{0} events waiting, {1} failed, {2} failed workflows today", h.pending, h.deadLetters, h.failedWorkflows), healthy ? "pass" : "warning"),
            info(t("Users"), site.users, "person"), info(t("Record types"), site.recordTypes, "symbol-class"));
        const modules = new Item(t("Modules"), vscode.TreeItemCollapsibleState.Collapsed, {}, async () => site.modules.map((m: any) => info(m.name, `${m.id} ${m.version}${m.plugin ? " · plugin" : ""}`, m.plugin ? "extensions" : "package")));
        modules.description = String(site.modules.length); modules.iconPath = new vscode.ThemeIcon("library");
        return [...rows, modules];
    }
}

export class DataTree extends Tree {
    protected async roots() {
        const types = await this.sites.types(), modules = [...new Set(types.map(x => x.module))];
        let names: Record<string, string> = {};
        try { names = Object.fromEntries((await this.sites.request("GET", "development/site")).modules.map((m: any) => [m.id, m.name])); } catch { /* without the right, ids are shown */ }
        return modules.sort((a, b) => (names[a] ?? a).localeCompare(names[b] ?? b)).map(m => {
            const i = new Item(names[m] ?? (m === "platform" ? t("Platform") : m), vscode.TreeItemCollapsibleState.Collapsed, {}, async () => types.filter(x => x.module === m).sort((a, b) => a.title.localeCompare(b.title)).map(x => this.type(x)));
            i.iconPath = new vscode.ThemeIcon("folder-library"); return i;
        });
    }

    type(x: TypeInfo, search?: string) {
        const i = new Item(x.title, vscode.TreeItemCollapsibleState.Collapsed, { type: x, search }, () => this.records(x, search));
        i.description = search ? `${x.key} · "${search}"` : x.key; i.contextValue = "type"; i.iconPath = new vscode.ThemeIcon(x.document ? "file-text" : "symbol-class");
        i.tooltip = new vscode.MarkdownString(`**${x.title}** \`${x.key}\`\n\n` + x.fields.map(f => `- \`${f.name}\` ${f.label} (${f.kind}${f.required ? ", " + t("required") : ""}${f.ref ? " → " + f.ref : ""})`).join("\n"));
        return i;
    }

    private async records(x: TypeInfo, search?: string, cursor?: string): Promise<Item[]> {
        const page = await this.sites.request("GET", `${x.key}?take=50${search ? "&search=" + encodeURIComponent(search) : ""}${cursor ? "&cursor=" + cursor : ""}`);
        const site = this.sites.active!;
        const items = page.items.map((r: any) => {
            const label = r.docNo ?? r.code ?? r.name ?? r.id, i = new Item(String(label), vscode.TreeItemCollapsibleState.None, { type: x, record: r });
            i.description = [r.name !== label ? r.name : null, r.status, r.date].filter(Boolean).join(" · "); i.contextValue = "record"; i.iconPath = new vscode.ThemeIcon("symbol-field");
            const uri = vscode.Uri.from({ scheme: "bagus-erp", authority: site.id, path: `/${x.key}/${r.id}.json` });
            i.resourceUri = uri; i.command = { command: "vscode.open", title: t("Open"), arguments: [uri] };
            return i;
        });
        if (page.nextCursor) { const more = new Item(t("More…"), vscode.TreeItemCollapsibleState.Collapsed, {}, () => this.records(x, search, page.nextCursor)); more.iconPath = new vscode.ThemeIcon("ellipsis"); items.push(more); }
        if (items.length === 0) items.push(info(search ? t("Nothing matches.") : t("No records yet."), ""));
        return items;
    }
}

const KINDS: [string, string, string][] = [["function", "Functions", "symbol-method"], ["workflow", "Workflows", "type-hierarchy-sub"], ["report", "Reports", "graph"], ["dashboard", "Dashboards", "dashboard"],
    ["page", "Pages", "browser"], ["webpart", "Web parts", "layout"], ["slot", "Page zones", "layout-panel"], ["custom-entity", "Custom record types", "symbol-structure"], ["custom-field", "Custom fields", "symbol-property"]];

export class ExtensionTree extends Tree {
    protected async roots() {
        const all: any[] = await this.sites.request("GET", "development/extensions");
        return KINDS.map(([kind, title, icon]) => {
            const mine = all.filter(x => x.kind === kind);
            const g = new Item(t(title), mine.length ? vscode.TreeItemCollapsibleState.Collapsed : vscode.TreeItemCollapsibleState.None, {}, async () => mine.map(x => {
                const i = new Item(x.title, vscode.TreeItemCollapsibleState.None, x); i.description = x.key === x.title ? x.detail ?? "" : x.key; i.tooltip = x.detail ?? undefined; i.contextValue = kind; i.iconPath = new vscode.ThemeIcon(icon);
                if (kind === "workflow") i.command = { command: "bagus.openWorkflow", title: t("Open"), arguments: [i] };
                else if (kind === "function") i.command = { command: "bagus.runFunction", title: t("Run"), arguments: [i] };
                else if (x.href) i.command = { command: "bagus.openInBrowser", title: t("Open"), arguments: [i] };
                return i;
            }));
            g.description = String(mine.length); g.iconPath = new vscode.ThemeIcon(icon); return g;
        });
    }
}

export class EventTree extends Tree {
    protected async roots() {
        const all: any[] = await this.sites.request("GET", "development/events?take=100");
        if (all.length === 0) return [info(t("No events yet."), "")];
        return all.map(e => {
            const i = new Item(e.type, vscode.TreeItemCollapsibleState.None, e);
            i.description = `${new Date(e.occurredAt).toLocaleString()} · ${t(e.status)}${e.attempts ? " · " + t("{0} attempts", e.attempts) : ""}`;
            i.tooltip = e.error ?? undefined; i.contextValue = "event-" + e.status;
            i.iconPath = new vscode.ThemeIcon(e.status === "DeadLetter" ? "error" : e.status === "Pending" ? "clock" : "check", e.status === "DeadLetter" ? new vscode.ThemeColor("errorForeground") : undefined);
            i.command = { command: "bagus.showEvent", title: t("Show"), arguments: [i] };
            return i;
        });
    }
}

export class PluginTree extends Tree {
    protected async roots() {
        const all: any[] = await this.sites.request("GET", "plugins");
        if (all.length === 0) return [info(t("No plugins installed."), "")];
        return all.map(p => {
            const i = new Item(p.name, vscode.TreeItemCollapsibleState.None, p);
            i.description = [p.live ? t("active") : null, p.staged ? t("waits for a restart") : null, p.removing ? t("removed at the next start") : null].filter(Boolean).join(" · ");
            i.tooltip = p.sha256 ? "SHA-256 " + p.sha256 : undefined; i.contextValue = p.hasPrevious ? "plugin-previous" : "plugin"; i.iconPath = new vscode.ThemeIcon("extensions");
            return i;
        });
    }
}
