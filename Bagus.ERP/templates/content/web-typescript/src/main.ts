import { createHmac, timingSafeEqual } from "node:crypto";
import { createServer, type IncomingMessage } from "node:http";
import { erp } from "./erp.ts";

const port = Number(process.env.PORT ?? 5090);
const secret = process.env.BAGUS_WEBHOOK_SECRET;
const css = "body{font:16px/1.5 system-ui,sans-serif;max-width:34rem;margin:12vh auto;padding:0 1rem;color:#16203a}h1{font-size:1.5rem}form{display:grid;gap:.7rem}label{display:grid;gap:.2rem}input,button{font:inherit;padding:.6rem;border:1px solid #b9c2d6;border-radius:8px}button{background:#2b59c3;color:#fff;border:0}.result{margin-top:1.4rem;padding:1rem;border-radius:8px;background:#eef2fb}";
const escape = (s: string) => s.replace(/[&<>"']/g, c => `&#${c.charCodeAt(0)};`);

async function first(type: string, field: string, value: string) {
  if (!value) return undefined;
  const page = await erp.list(type, { take: 5, filters: { [field]: "=" + value } });
  return page.items.find(x => String(x[field]).toLowerCase() === value.toLowerCase());
}

/** Undefined when the number and the customer code do not belong together. Do not tell visitors which of the two was wrong. */
async function findOrder(number: string, customer: string) {
  const order = await first("sales-orders", "docNo", number);
  const partner = await first("partners", "code", customer);
  return order && partner && order.partnerId === partner.id ? order : undefined;
}

function page(result = "") {
  return `<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>Track your order</title><style>${css}</style>
<h1>Track your order</h1><form method="post"><label>Order number <input name="number" required maxlength="40"></label><label>Customer code <input name="customer" required maxlength="40"></label><button>Show status</button></form>${result && `<p class="result">${result}</p>`}</html>`;
}

async function read(request: IncomingMessage, limit = 1_000_000) {
  const chunks: Buffer[] = [];
  let size = 0;
  for await (const c of request) {
    if ((size += c.length) > limit) throw new Error("Request is too large");
    chunks.push(c);
  }
  return Buffer.concat(chunks).toString("utf8");
}

// Deliveries are repeated after a failure. Store the ids in your database when this app has more than one instance.
const seen = new Map<string, number>();

function accept(body: string, timestamp: string, signature: string): boolean {
  if (!secret || !/^\d+$/.test(timestamp) || Math.abs(Date.now() / 1000 - Number(timestamp)) > 300) return false;
  const expected = Buffer.from("sha256=" + createHmac("sha256", secret).update(`${timestamp}.${body}`).digest("hex"));
  const given = Buffer.from(signature);
  if (expected.length !== given.length || !timingSafeEqual(expected, given)) return false;
  for (const [id, at] of seen) if (at < Date.now() - 3_600_000) seen.delete(id);
  const event = JSON.parse(body);
  if (!seen.has(event.id)) {
    seen.set(event.id, Date.now());
    console.log(event.type, event.data);
  }
  return true;
}

createServer(async (request, response) => {
  try {
    if (request.method === "POST" && request.url === "/bagus") {
      const ok = accept(await read(request), String(request.headers["x-bagus-timestamp"] ?? ""), String(request.headers["x-bagus-signature"] ?? ""));
      response.writeHead(ok ? 200 : 401).end();
      return;
    }
    if (request.url !== "/") {
      response.writeHead(404).end();
      return;
    }
    let result = "";
    if (request.method === "POST") {
      const form = new URLSearchParams(await read(request, 2000));
      const order = await findOrder((form.get("number") ?? "").trim(), (form.get("customer") ?? "").trim());
      result = order ? `Order <b>${escape(order.docNo)}</b> of ${escape(order.date)}: <b>${escape(order.status)}</b>` : "No order matches this number and customer code.";
    }
    response.writeHead(200, { "Content-Type": "text/html; charset=utf-8" }).end(page(result));
  } catch (e) {
    console.error(e);
    response.writeHead(500).end("Something went wrong. Try again later.");
  }
}).listen(port, "localhost", () => console.log(`http://localhost:${port}`));
