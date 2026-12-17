// Runs the tests inside a real VS Code against a demo site: BAGUS_URL (default http://localhost:5080), user admin, password Demo12345!.
// VS Code is taken from VSCODE_PATH, the installed one, or downloaded once.
import { runTests } from "@vscode/test-electron";
import * as path from "node:path";
import * as fs from "node:fs";
import { execSync } from "node:child_process";

function installed(): string | undefined {
    if (process.env.VSCODE_PATH) return process.env.VSCODE_PATH;
    try {
        const cmd = execSync(process.platform === "win32" ? "where code.cmd" : "command -v code", { encoding: "utf8" }).split(/\r?\n/)[0].trim();
        const exe = process.platform === "win32" ? path.resolve(path.dirname(cmd), "..", "Code.exe") : undefined;
        return exe && fs.existsSync(exe) ? exe : undefined;
    } catch { return undefined; }
}

async function main() {
    const root = path.resolve(__dirname, "..", "..");
    const workspace = path.join(root, "test-workspace");
    try {
        await runTests({
            vscodeExecutablePath: installed(), extensionDevelopmentPath: root, extensionTestsPath: path.join(__dirname, "suite.js"),
            launchArgs: [workspace, "--disable-extensions", "--locale=en", "--skip-welcome", "--skip-release-notes", "--disable-workspace-trust"],
            extensionTestsEnv: { BAGUS_URL: process.env.BAGUS_URL ?? "http://localhost:5080" }
        });
    } catch (e) { console.error(e); process.exit(1); }
}
main();
