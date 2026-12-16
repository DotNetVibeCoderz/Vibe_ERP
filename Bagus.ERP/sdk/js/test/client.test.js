// Runs against a demo server: BAGUS_URL=http://localhost:5080 npm test
import test from "node:test";
import assert from "node:assert/strict";
import { BagusClient, BagusError } from "../index.js";
const url = process.env.BAGUS_URL;
const make = extra => new BagusClient({ baseUrl: url ?? "http://x", userName: "admin", password: "Demo12345!", ...extra });

test("round trip against a server", { skip: !url && "set BAGUS_URL" }, async () => {
  const c = make(), code = "JS-" + Date.now();
  const p = await c.create("partners", { code, name: "Dari JavaScript", isCustomer: true });
  const u = await c.update("partners", p.id, { name: "Diubah", version: p.version });
  assert.equal(u.name, "Diubah");
  await assert.rejects(c.update("partners", p.id, { name: "x", version: p.version }), e => e instanceof BagusError && e.status === 409 && e.code === "conflict");
  assert.equal((await c.list("partners", { filters: { code } })).items.length, 1);
  let n = 0; for await (const _ of c.all("journals")) if (++n > 250) break; assert.ok(n > 250);
  const item = (await c.list("items", { search: "TG-001" })).items[0], so = await c.create("sales-orders", { partnerId: p.id, lines: [{ itemId: item.id, qty: 1 }] });
  assert.equal((await c.act("sales-orders", so.id, "submit")).status !== "Draft", true);
  assert.equal((await c.import("partners", "p.csv", `code,name\n${code}-2,Impor\n`, { dryRun: true })).applied, false);
  assert.ok((await c.import("partners", "p.csv", "code,name\n,Tanpa kode\n")).errors.length > 0);
  assert.equal(new TextDecoder().decode((await c.exportDashboard("executive")).data.slice(0, 4)), "%PDF");
  assert.ok((await c.call("inventory-stock-on-hand", { itemCode: "TG-001" })).qty >= 0);
  assert.ok((await c.report("trial-balance")).rows.length > 5);
  await c.deactivate("partners", p.id);
});

test("retries with the same idempotency key and renews an expired token", async () => {
  const keys = []; let calls = 0, tokens = 0;
  const c = make({ baseUrl: "http://fake", fetch: async (u, o) => {
    if (u.endsWith("/api/token")) { tokens++; return Response.json({ accessToken: "t" + tokens, expiresIn: 3600 }); }
    keys.push(o.headers["Idempotency-Key"]); calls++;
    if (calls === 1) throw new TypeError("network");
    if (calls === 2) return new Response("", { status: 503 });
    if (calls === 3) return new Response("", { status: 401 });
    return Response.json({ id: "1" }, { status: 201 });
  } });
  assert.equal((await c.create("partners", {})).id, "1");
  assert.equal(new Set(keys).size, 1); assert.equal(tokens, 2);
});
