import { erp } from "./erp.ts";

const day = (offset: number) => new Date(Date.now() + offset * 86_400_000).toISOString().slice(0, 10);

let total = 0;
for await (const invoice of erp.all("sales-invoices", { from: day(-30), to: day(0), filters: { status: "Posted" } })) {
  total += invoice.total;
  console.log(invoice.docNo, invoice.date, invoice.total.toLocaleString());
}
console.log("Total:", total.toLocaleString());
