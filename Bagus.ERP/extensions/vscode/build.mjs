// Bundles the extension with the JavaScript SDK and copies the workflow canvas of the web app, so both stay one implementation.
import * as esbuild from "esbuild";
import { cpSync, mkdirSync, copyFileSync } from "node:fs";
const production = process.argv.includes("--production"), watch = process.argv.includes("--watch");
mkdirSync("media/workflow", { recursive: true });
for (const f of ["shell.js", "designer.js", "designer.css"]) copyFileSync(`../../src/Host/BagusErp.Web/wwwroot/workflow/${f}`, `media/workflow/${f}`);
copyFileSync("../../assets/icon.png", "media/icon.png");
copyFileSync("../../LICENSE", "LICENSE");
const common = { bundle: true, platform: "node", format: "cjs", target: "node20", external: ["vscode", "mocha"], sourcemap: !production, minify: production, logLevel: "warning" };
const builds = [esbuild.context({ ...common, entryPoints: ["src/extension.ts"], outfile: "dist/extension.js" })];
if (!production) builds.push(esbuild.context({ ...common, entryPoints: ["src/test/run.ts", "src/test/suite.ts"], outdir: "dist/test" }));
for (const c of await Promise.all(builds)) { if (watch) await c.watch(); else { await c.rebuild(); await c.dispose(); } }
