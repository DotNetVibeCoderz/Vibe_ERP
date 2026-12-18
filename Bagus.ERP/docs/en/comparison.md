# Comparison with Odoo and ERPNext

Written 2026-12-17 to decide what to build next. It compares whether a feature exists, not how good it is. Bagus ERP is much younger and has no production users yet.

✅ there · 🔶 partly · ⬜ missing · ? not checked. A number is the planned version in [PLAN.md](https://github.com/DotNetVibeCoderz/Vibe_ERP/blob/main/Bagus.ERP/PLAN.md).

## Finance

| Feature | Odoo | ERPNext | Bagus ERP | Plan or note |
| --- | :-: | :-: | :-: | --- |
| General ledger, receivables, payables, assets, budgets, bank statements, closing | ✅ | ✅ | ✅ |  |
| Credit and debit notes | ✅ | ✅ | ✅ | 0.2 |
| e-Faktur, PPh 21 (TER), BPJS | ? | ? | 🔶 | Built in, not yet reviewed by a tax consultant |
| Withholding tax slips | ✅ | ✅ | ✅ | |
| Revaluation of foreign balances | ✅ | ✅ | ✅ | |
| Consolidation with eliminations | ✅ | 🔶 | 🔶 | Eliminations are proposed; no average rates or translation reserve |
| Cost centers and accounting dimensions | ✅ | ✅ | 🔶 | Cost centers; no further dimensions |
| Deferred revenue and expense, recurring journals | ✅ | ✅ | ✅ | |
| Payment terms in instalments, reminders (dunning), payment requests | ✅ | ✅ | ✅ | |
| Bank matching rules and batch payment files | ✅ | ✅ | 🔶 | Rules and a transfer list to export; no bank-specific file formats |
| Loans, bank guarantees, shareholders | ✅ | ✅ | ✅ | |
| Online payments (QRIS, virtual account, cards) | ✅ | ✅ | ✅ | Midtrans, Xendit, DOKU, Duitku and iPaymu built in; others through plugins |
| Expense claims and cash advances | ✅ | ✅ | ✅ | |
| ESG reporting | ✅ | ⬜ | ⬜ | Later |
## Sales and CRM

| Feature | Odoo | ERPNext | Bagus ERP | Plan or note |
| --- | :-: | :-: | :-: | --- |
| Leads, pipeline, quotation to cash | ✅ | ✅ | ✅ |  |
| Point of sale | ✅ | ✅ | 🔶 | Works offline, cashier shifts. No restaurant tables |
| Price lists | ✅ | ✅ | ✅ |  |
| Promotions, coupons, loyalty | ✅ | ✅ | 🔶 | Promotions and coupons; loyalty as a sample plugin |
| Subscriptions and recurring invoices | ✅ | ✅ | ✅ | |
| Salespeople, territories, targets, commission | ✅ | ✅ | ✅ | |
| Product bundles, blanket orders, contracts | ✅ | ✅ | ✅ | |
| Rental | ✅ | ⬜ | ✅ | Invoiced for the days used |
| Electronic signature | ✅ | ⬜ | 🔶 | Drawn signature with the document hash; not a certified signature (PSrE) |
## Inventory and purchasing

| Feature | Odoo | ERPNext | Bagus ERP | Plan or note |
| --- | :-: | :-: | :-: | --- |
| Average and FIFO cost, batches, bins, transfers, counts | ✅ | ✅ | ✅ |  |
| Requisition, RFQ, order, receipt, three-way match | ✅ | ✅ | ✅ |  |
| Reorder points and suggestions | ✅ | ✅ | ✅ |  |
| Serial numbers, landed cost | ✅ | ✅ | ✅ | |
| Variants, several units of measure per item, expiry dates | ✅ | ✅ | ✅ | |
| Reservation, picking, packing, putaway, shipping carriers | ✅ | ✅ | 🔶 | Reservation, pick and put-away lists, carriers; no packing step |
| Barcode screen for warehouse staff | ✅ | 🔶 | ✅ | Counting stock with a scanner or a phone camera |
| Dropshipping, consignment | ✅ | ✅ | 🔶 | Dropshipping; no consignment |
| Supplier quotations compared, supplier scorecard | 🔶 | ✅ | ✅ | |
## Manufacturing and assets

| Feature | Odoo | ERPNext | Bagus ERP | Plan or note |
| --- | :-: | :-: | :-: | --- |
| BOM, routing, work orders, MRP, inspections | ✅ | ✅ | ✅ |  |
| Finite-capacity scheduling | ✅ | ✅ | ✅ | |
| Job cards and shop floor screen, downtime | ✅ | ✅ | ✅ | |
| Subcontracting, by-products, disassembly | ✅ | ✅ | ✅ | |
| Forecast and master production schedule | ✅ | ✅ | ✅ | Planned demand that MRP counts |
| Engineering changes (PLM) | ✅ | 🔶 | 🔶 | Revisions of a bill of materials; no drawings or approvals of their own |
| Maintenance of equipment, repairs | ✅ | ✅ | ✅ | Preventive orders are drafted when due |
| Non-conformance, corrective action, procedures | 🔶 | ✅ | 🔶 | Non-conformances with cause and prevention; no procedures |
| Fleet | ✅ | ✅ | ✅ | |
## People

| Feature | Odoo | ERPNext | Bagus ERP | Plan or note |
| --- | :-: | :-: | :-: | --- |
| Employees, attendance, leave, payroll | ✅ | ✅ | ✅ |  |
| THR, employee loans, extra pay components | 🔶 | ✅ | ✅ | |
| Shifts, overtime approval, leave allocation rules | ✅ | ✅ | ✅ | Carry-over of leave as a parameter |
| Recruitment, onboarding, exit | ✅ | ✅ | ✅ | |
| Appraisals, training, skills | ✅ | ✅ | ✅ | |
| Employee self-service on the phone | ✅ | ✅ | ✅ | My page: leave, payslips, requests |
## Services, marketing, website

| Feature | Odoo | ERPNext | Bagus ERP | Plan or note |
| --- | :-: | :-: | :-: | --- |
| Projects, tasks, timesheets, tickets | ✅ | ✅ | ✅ |  |
| Service level agreements, warranty claims | ✅ | ✅ | ✅ | Calendar hours, not working hours |
| Staff planning, appointments, field service | ✅ | 🔶 | ✅ | |
| Customer and supplier portal | ✅ | ✅ | ✅ | Invoices, orders, payment links, tickets; suppliers confirm orders |
| Website, shop, blog, forum, e-learning, live chat | ✅ | 🔶 | 🔶 | A shop in the portal for customers who sign in. No site builder, blog or forum; connect one through the API |
| E-mail, SMS, social and event marketing, surveys | ✅ | 🔶 | 🔶 | E-mail campaigns with unsubscribe links and surveys; no SMS or events |
## Platform

| Feature | Odoo | ERPNext | Bagus ERP | Plan or note |
| --- | :-: | :-: | :-: | --- |
| Custom fields, custom types, approval rules, dashboards and reports by users | ✅ | ✅ | ✅ | Odoo: Studio |
| Sort, filter and group every list by column | ✅ | ✅ | ✅ | 0.2 |
| Saved views, calendar, print designer | ✅ | ✅ | ✅ | |
| User-built workflow automation | ✅ | ✅ | ✅ | Canvas with branches, loops, waiting, tasks for people, web services and incoming webhooks; see [Workflows](workflows.md) |
| Attachments and comments | ✅ | ✅ | ✅ |  |
| Document management, knowledge base, spreadsheets | ✅ | 🔶 | 🔶 | Documents with versions and expiry, articles for staff and customers; no spreadsheets |
| Team chat, telephone, WhatsApp | ✅ | 🔶 | 🔶 | WhatsApp messages through the Cloud API; no chat or telephone |
| AI assistant | ✅ | ? | ✅ |  |
| IoT | ✅ | ? | ✅ | HTTP and MQTT |
| 3D warehouse | ? | ? | ✅ |  |
| REST, gRPC, live updates, webhooks, SDKs in six languages | 🔶 | 🔶 | ✅ |  |
| Marketplace of add-ons | ✅ | ✅ | 🔶 | A plugin catalogue with checked downloads; no store with payments |
| BI tools (OData, read views) | 🔶 | 🔶 | ✅ | OData v4 feed, read only |
| Questions about documents, reading supplier invoices | 🔶 | ? | ✅ | With an AI model of your choice |
| Passkeys | ✅ | ? | ✅ | |
| Right-to-left languages | ✅ | ✅ | 🔶 | Layout ready; no right-to-left translation included |
| Desktop application | ⬜ | ⬜ | 🔶 | The warehouse in 3D; the rest of the work stays in the browser |
| MySQL, MariaDB | ⬜ | ✅ | ✅ | Same migrations for both, tested in CI on MySQL 8.4 and MariaDB 11.4 |
| Oracle | ⬜ | ⬜ | ⬜ | Not planned: its EF Core 10 provider is not under a permissive licence |
| Country packs | ✅ | ✅ | 🔶 | Indonesia only |
## Sources and limits

- Odoo: the [list of apps](https://www.odoo.com/page/all-apps) and the 19.0 documentation index for [finance](https://www.odoo.com/documentation/19.0/applications/finance.html) and [supply chain](https://www.odoo.com/documentation/19.0/applications/inventory_and_mrp.html). Some Odoo features need the paid Enterprise edition; those pages do not say which.
- ERPNext: names of the document types in the public repositories [erpnext](https://github.com/frappe/erpnext) and [hrms](https://github.com/frappe/hrms), and their documentation. Only names were read. Both are GPL or similar, so no code was read or copied.
- Neither product was installed for this comparison. Where the sources were not specific, the marks rest on general knowledge and may be out of date. Corrections are welcome.
