import { openWorkflow, webApi } from "./shell.js";

let page = null;
export async function open(root, self, options) {
    page?.destroy(); page = null;
    page = await openWorkflow(root, { ...options, api: webApi, back: () => self.invokeMethodAsync("Back"), onCreated: id => self.invokeMethodAsync("Created", id) });
}
export function close() { page?.destroy(); page = null; }
