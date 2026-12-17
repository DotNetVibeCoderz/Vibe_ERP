import * as vscode from "vscode";
import { Sites } from "./sites";

const t = vscode.l10n.t;

/** Rules of Bagus ERP that a compiler cannot see. Each is a pattern on one line of C#, with the reason people need. */
export const RULES: { id: string; pattern: RegExp; text: () => string }[] = [
    { id: "dated-rate", pattern: /\b(?:ppn|pph\w*|vat|tax\w*|bpjs\w*|rate)\s*(?:=|\*|:)\s*0?\.\d+m?\b/i, text: () => t("Tax rates and BPJS values are dated data. Add a dated row instead of a number in code.") },
    { id: "guid", pattern: /\bGuid\.(?:NewGuid|CreateVersion7)\(\)/, text: () => t("New ids come from SequentialId.Next(): FIFO and paging rely on their order.") },
    { id: "money-double", pattern: /\b(?:double|float)\s+(?:\w*(?:price|amount|total|cost|salary|tax|balance)\w*)\b/i, text: () => t("Money is decimal, never double or float.") },
    { id: "posted-delete", pattern: /\b(?:Remove|ExecuteDelete(?:Async)?)\b.*\b(?:Journal|Invoice|Payment|Posted)\w*/, text: () => t("Posted financial data is never deleted, only reversed.") },
    { id: "db-in-component", pattern: /@inject\s+(?:BagusErp\.\S*)?ErpDbContext\b/, text: () => t("Pages open a scope per operation with Ui.Try; do not inject the database context into a component.") }
];

export function check(text: string): { line: number; start: number; end: number; rule: string; message: string }[] {
    const found = [];
    const lines = text.split(/\r?\n/);
    for (let i = 0; i < lines.length; i++) {
        if (/^\s*\/\//.test(lines[i])) continue;
        for (const r of RULES) { const m = r.pattern.exec(lines[i]); if (m) found.push({ line: i, start: m.index, end: m.index + m[0].length, rule: r.id, message: r.text() }); }
    }
    return found;
}

export function registerRules(context: vscode.ExtensionContext) {
    const diagnostics = vscode.languages.createDiagnosticCollection("bagus");
    const update = (doc: vscode.TextDocument) => {
        if (!vscode.workspace.getConfiguration("bagus").get("checkRules", true) || !["csharp", "razor", "aspnetcorerazor"].includes(doc.languageId)) { diagnostics.delete(doc.uri); return; }
        diagnostics.set(doc.uri, check(doc.getText()).map(f => {
            const d = new vscode.Diagnostic(new vscode.Range(f.line, f.start, f.line, f.end), f.message, vscode.DiagnosticSeverity.Warning);
            d.source = "Bagus ERP"; d.code = f.rule; return d;
        }));
    };
    context.subscriptions.push(diagnostics, vscode.workspace.onDidOpenTextDocument(update), vscode.workspace.onDidChangeTextDocument(e => update(e.document)), vscode.workspace.onDidCloseTextDocument(d => diagnostics.delete(d.uri)));
    vscode.workspace.textDocuments.forEach(update);
}

/** Suggestions in workflow files and C#: type keys, field names, event names and functions of the site in use. */
export function registerCompletion(context: vscode.ExtensionContext, sites: Sites) {
    let events: Promise<string[]> | undefined, functions: Promise<{ key: string; title: string }[]> | undefined;
    sites.onDidChange(() => { events = undefined; functions = undefined; });
    const items = (values: [string, string?][], kind: vscode.CompletionItemKind, range?: vscode.Range) => values.map(([v, d]) => { const c = new vscode.CompletionItem(v, kind); c.detail = d; c.range = range; return c; });

    const workflow = vscode.languages.registerCompletionItemProvider({ language: "json", pattern: "**/*.workflow.json" }, {
        async provideCompletionItems(doc, pos) {
            if (!sites.active) return [];
            const before = doc.lineAt(pos).text.slice(0, pos.character), m = /"(\w+)"\s*:\s*"([^"]*)$/.exec(before);
            if (!m) return [];
            const range = new vscode.Range(pos.line, pos.character - m[2].length, pos.line, pos.character);
            const types = await sites.types();
            try {
                switch (m[1]) {
                    case "source": return items(types.map(x => [x.key, x.title]), vscode.CompletionItemKind.Class, range);
                    case "eventPattern": return items((await (events ??= sites.request<string[]>("GET", "development/event-names"))).map(e => [e]), vscode.CompletionItemKind.Event, range);
                    case "target": {
                        const kind = /"kind"\s*:\s*"(\w+)"/.exec(doc.getText(new vscode.Range(Math.max(0, pos.line - 6), 0, pos.line + 1, 0)))?.[1];
                        if (kind === "Function") return items((await (functions ??= sites.request<any[]>("GET", "functions"))).map(f => [f.key, f.title]), vscode.CompletionItemKind.Function, range);
                        if (kind && ["Find", "Create", "Update", "Convert", "Attach", "Comment"].includes(kind)) return items(types.map(x => [x.key, x.title]), vscode.CompletionItemKind.Class, range);
                        if (kind === "Task" || kind === "Notify") return items([["manager", t("Manager of the person who started it")], ["{user}", t("The person who started it")]], vscode.CompletionItemKind.User, range);
                        return [];
                    }
                    default: return [];
                }
            } catch { return []; }
        }
    }, "\"");

    const csharp = vscode.languages.registerCompletionItemProvider("csharp", {
        async provideCompletionItems(doc, pos) {
            if (!sites.active) return [];
            const before = doc.lineAt(pos).text.slice(0, pos.character), m = /(Ref\s*=\s*|ListAsync\(\s*|GetAsync\(\s*|CreateAsync\(\s*)"([a-z0-9-]*)$/.exec(before);
            if (!m) return [];
            const range = new vscode.Range(pos.line, pos.character - m[2].length, pos.line, pos.character);
            try { return items((await sites.types()).map(x => [x.key, x.title]), vscode.CompletionItemKind.Class, range); } catch { return []; }
        }
    }, "\"");
    context.subscriptions.push(workflow, csharp);
}
