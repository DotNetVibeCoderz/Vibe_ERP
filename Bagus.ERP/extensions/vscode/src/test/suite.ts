import * as vscode from "vscode";
import * as assert from "node:assert/strict";
import * as fs from "node:fs";
import * as path from "node:path";
import Mocha from "mocha";
import type { BagusApi } from "../extension";
import { Item } from "../trees";
import { check } from "../rules";
import { sdkCode } from "../code";
import { toFile, pushWorkflow, pullWorkflows } from "../designer";

const URL = process.env.BAGUS_URL ?? "http://localhost:5080";
const root = path.resolve(__dirname, "..", "..");
const workspace = () => vscode.workspace.workspaceFolders![0].uri;
const labels = (items: vscode.TreeItem[]) => items.map(i => String(i.label));

async function children(tree: vscode.TreeDataProvider<Item>, item?: Item) { return (await tree.getChildren(item)) as Item[]; }

export function run(): Promise<void> {
    const mocha = new Mocha({ ui: "bdd", timeout: 60_000, color: true });
    mocha.suite.emit("pre-require", globalThis, "suite", mocha);

    describe("Bagus ERP extension", () => {
        let api: BagusApi;

        before(async () => {
            api = await vscode.extensions.getExtension("GravicodeStudios.bagus-erp")!.activate();
            for (const s of api.sites.all) await api.sites.remove(s.id);
            await api.sites.add({ name: "demo", url: URL, auth: "password", user: "admin" }, "Demo12345!");
        });

        it("refuses a wrong password and plain http to another computer, and stores nothing", async () => {
            await assert.rejects(api.sites.add({ name: "bad", url: URL, auth: "password", user: "admin" }, "wrong"));
            await assert.rejects(api.sites.add({ name: "far", url: "http://erp.example.com", auth: "password", user: "admin" }, "x"), /https/);
            assert.deepEqual(api.sites.all.map(s => s.name), ["demo"]);
        });

        it("registers every command of the manifest", async () => {
            const all = await vscode.commands.getCommands(true);
            const manifest = JSON.parse(fs.readFileSync(path.join(root, "package.json"), "utf8"));
            for (const c of manifest.contributes.commands) assert.ok(all.includes(c.command), c.command);
        });

        it("shows the site with its version and health", async () => {
            const [site] = await children(api.trees.site);
            const details = await children(api.trees.site, site);
            assert.ok(labels(details).includes("Version"), labels(details).join());
            assert.ok(labels(details).includes("Health"));
        });

        it("browses record types and records, and opens a record as a file that can be saved", async () => {
            const modules = await children(api.trees.data);
            assert.ok(modules.length >= 5);
            const types = (await Promise.all(modules.map(m => children(api.trees.data, m)))).flat();
            const partners = types.find(t => t.data.type?.key === "partners")!;
            assert.ok(partners, labels(types).join());
            const records = await children(api.trees.data, partners);
            assert.ok(records.length > 3);
            const uri = records[0].resourceUri!;
            const text = new TextDecoder().decode(await vscode.workspace.fs.readFile(uri));
            const record = JSON.parse(text);
            assert.ok(record.id && record.version !== undefined);
            const changed = { ...record, name: record.name + " ✓" };
            await vscode.workspace.fs.writeFile(uri, new TextEncoder().encode(JSON.stringify(changed)));
            const again = JSON.parse(new TextDecoder().decode(await vscode.workspace.fs.readFile(uri)));
            assert.equal(again.name, record.name + " ✓");
            // The old version is refused: somebody else changed it in the meantime.
            await assert.rejects(Promise.resolve(vscode.workspace.fs.writeFile(uri, new TextEncoder().encode(text))));
            await vscode.workspace.fs.writeFile(uri, new TextEncoder().encode(JSON.stringify({ ...again, name: record.name })));
        });

        it("makes a template for a new document with its fields and lines", async () => {
            const uri = await api.records.template("sales-orders");
            const draft = JSON.parse(new TextDecoder().decode(await vscode.workspace.fs.readFile(uri)));
            assert.ok(Array.isArray(draft.lines));
            assert.match(draft.date, /^\d{4}-\d{2}-\d{2}$/);
            assert.equal(draft.docNo, undefined);
        });

        it("lists functions, workflows and the other extension points", async () => {
            const groups = await children(api.trees.extensions);
            const functions = groups.find(g => g.label === "Functions")!;
            assert.ok(Number(functions.description) > 0);
            assert.ok(labels(await children(api.trees.extensions, functions)).length > 0);
            assert.ok(Number(groups.find(g => g.label === "Workflows")!.description) > 0);
        });

        it("lists events and plugins", async () => {
            const events = await children(api.trees.events);
            assert.ok(events.length > 0 && !events[0].iconPath?.toString().includes("warning"), labels(events).join());
            const plugins = await children(api.trees.plugins);
            assert.ok(plugins.length > 0);
        });

        it("sends a workflow file to the site, updates it and pulls it back", async () => {
            const file = vscode.Uri.joinPath(workspace(), "remind.workflow.json");
            const first = await pushWorkflow(api.sites, file);
            const second = await pushWorkflow(api.sites, file);
            assert.equal(second.saved.id, first.saved.id);
            const folder = vscode.Uri.joinPath(workspace(), "pulled");
            assert.ok(await pullWorkflows(api.sites, folder) >= 3);
            const pulled = JSON.parse(new TextDecoder().decode(await vscode.workspace.fs.readFile(vscode.Uri.joinPath(folder, "vscode-test-remind.workflow.json"))));
            assert.equal(pulled.steps.nodes[0].input.total, "=1+2");
            assert.equal(pulled.hookKey, undefined);
            await vscode.workspace.fs.delete(folder, { recursive: true });
            await api.sites.request("DELETE", "workflows/" + first.saved.id).catch(() => { /* deactivating is enough */ });
        });

        it("opens a workflow file in the designer", async () => {
            const file = vscode.Uri.joinPath(workspace(), "remind.workflow.json");
            await vscode.commands.executeCommand("vscode.openWith", file, "bagus.workflowDesigner");
            const tab = vscode.window.tabGroups.activeTabGroup.activeTab!;
            assert.ok(tab.input instanceof vscode.TabInputCustom && tab.input.viewType === "bagus.workflowDesigner");
            await vscode.commands.executeCommand("workbench.action.closeActiveEditor");
            assert.equal(toFile({ id: "x", code: "c", steps: "[]", hookKey: "k", custom: {} }), JSON.stringify({ code: "c", steps: [] }, null, 2) + "\n");
        });

        it("suggests record types in workflow files", async () => {
            const doc = await vscode.workspace.openTextDocument({ language: "json", content: '{ "source": "' });
            // Completion is registered for *.workflow.json files; use the real one.
            const file = await vscode.workspace.openTextDocument(vscode.Uri.joinPath(workspace(), "remind.workflow.json"));
            const editor = await vscode.window.showTextDocument(file);
            await editor.edit(e => e.insert(new vscode.Position(1, 0), '  "source": "\n'));
            const list = await vscode.commands.executeCommand<vscode.CompletionList>("vscode.executeCompletionItemProvider", file.uri, new vscode.Position(1, 13), "\"");
            assert.ok(list.items.some(i => i.label === "partners"), list.items.map(i => i.label).slice(0, 10).join());
            await vscode.commands.executeCommand("workbench.action.revertAndCloseActiveEditor");
            void doc;
        });

        it("warns about the rules of Bagus ERP in C#", async () => {
            const rules = check(fs.readFileSync(path.join(workspace().fsPath, "Rules.cs"), "utf8")).map(f => f.rule);
            assert.deepEqual(rules.sort(), ["dated-rate", "guid", "money-double"]);
            assert.equal(check("// var ppn = 0.11m;").length, 0);
        });

        it("writes working SDK code for each language", async () => {
            const types = await api.sites.types(), partners = types.find(t => t.key === "partners")!;
            for (const language of ["C#", "TypeScript", "Python", "Go", "Java"]) {
                assert.ok(sdkCode(language, partners, URL).includes('"partners"'), language);
                assert.ok(!sdkCode(language, partners, URL, "id-1").includes("Demo12345"), language);
            }
        });

        it("has an Indonesian text for every text", () => {
            const bundle = JSON.parse(fs.readFileSync(path.join(root, "l10n", "bundle.l10n.id.json"), "utf8"));
            const missing: string[] = [];
            for (const f of fs.readdirSync(path.join(root, "src")).filter(f => f.endsWith(".ts")))
                for (const m of fs.readFileSync(path.join(root, "src", f), "utf8").matchAll(/\bt\(\s*"((?:[^"\\]|\\.)*)"/g)) { const text = JSON.parse(`"${m[1]}"`); if (!(text in bundle)) missing.push(text); }
            assert.deepEqual(missing, []);
            const en = JSON.parse(fs.readFileSync(path.join(root, "package.nls.json"), "utf8")), id = JSON.parse(fs.readFileSync(path.join(root, "package.nls.id.json"), "utf8"));
            assert.deepEqual(Object.keys(id).sort(), Object.keys(en).sort());
        });

        after(async () => { for (const s of api.sites.all) await api.sites.remove(s.id); });
    });

    return new Promise((ok, fail) => mocha.run(failures => failures ? fail(new Error(`${failures} tests failed`)) : ok()));
}
