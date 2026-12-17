# Comparison with Odoo and ERPNext

Written 2026-12-17 to decide what to build next. It compares whether a feature exists, not how good it is. Bagus ERP is much younger and has no production users yet.

✅ there · 🔶 partly · ⬜ missing · ? not checked. A number is the planned version in [PLAN.md](../../PLAN.md).

## Finance

| Feature | Odoo | ERPNext | Bagus ERP | Plan or note |
| --- | :-: | :-: | :-: | --- |
| General ledger, receivables, payables, assets, budgets, bank statements, closing | ✅ | ✅ | ✅ |  |
| Credit and debit notes | ✅ | ✅ | ✅ | 0.2 |
| e-Faktur, PPh 21 (TER), BPJS | ? | ? | 🔶 | Built in, not yet reviewed by a tax consultant |
| Withholding tax slips | ✅ | ✅ | ✅ | |
| Revaluation of foreign balances | ✅ | ✅ | ✅ | |
| Consolidation with eliminations | ✅ | 🔶 | 🔶 | Eliminations are proposed; no average rates or translation reserve |
| Cost centers and accounting dimensions | ✅ | ✅ | ⬜ | 0.5 |
| Deferred revenue and expense, recurring journals | ✅ | ✅ | ⬜ | 0.5 |
| Payment terms in instalments, reminders (dunning), payment requests | ✅ | ✅ | ⬜ | 0.5 |
| Bank matching rules and batch payment files | ✅ | ✅ | 🔶 | Matching by hand or by amount; rules in 0.5 |
| Loans, bank guarantees, shareholders | ✅ | ✅ | ⬜ | 0.5 |
| Online payments (QRIS, virtual account, cards) | ✅ | ✅ | ⬜ | 0.5 |
| Expense claims and cash advances | ✅ | ✅ | ⬜ | 0.5 |
| ESG reporting | ✅ | ⬜ | ⬜ | Later |
## Sales and CRM

| Feature | Odoo | ERPNext | Bagus ERP | Plan or note |
| --- | :-: | :-: | :-: | --- |
| Leads, pipeline, quotation to cash | ✅ | ✅ | ✅ |  |
| Point of sale | ✅ | ✅ | 🔶 | Works offline. No cashier shifts or restaurant tables yet, 0.5 |
| Price lists | ✅ | ✅ | ✅ |  |
| Promotions, coupons, loyalty | ✅ | ✅ | 🔶 | Loyalty as a sample plugin; 0.5 |
| Subscriptions and recurring invoices | ✅ | ✅ | ⬜ | 0.5 |
| Salespeople, territories, targets, commission | ✅ | ✅ | 🔶 | Salespeople and commission; territories and targets in 0.5 |
| Product bundles, blanket orders, contracts | ✅ | ✅ | ⬜ | 0.5 |
| Rental | ✅ | ⬜ | ⬜ | 0.7 |
| Electronic signature | ✅ | ⬜ | ⬜ | 0.7 |
## Inventory and purchasing

| Feature | Odoo | ERPNext | Bagus ERP | Plan or note |
| --- | :-: | :-: | :-: | --- |
| Average and FIFO cost, batches, bins, transfers, counts | ✅ | ✅ | ✅ |  |
| Requisition, RFQ, order, receipt, three-way match | ✅ | ✅ | ✅ |  |
| Reorder points and suggestions | ✅ | ✅ | ✅ |  |
| Serial numbers, landed cost | ✅ | ✅ | ✅ | |
| Variants, several units of measure per item, expiry dates | ✅ | ✅ | ⬜ | 0.6 |
| Reservation, picking, packing, putaway, shipping carriers | ✅ | ✅ | ⬜ | 0.6 |
| Barcode screen for warehouse staff | ✅ | 🔶 | ⬜ | Barcodes are stored and used at the till; 0.6 |
| Dropshipping, consignment | ✅ | ✅ | ⬜ | 0.6 |
| Supplier quotations compared, supplier scorecard | 🔶 | ✅ | 🔶 | RFQ without comparison or scorecard; 0.6 |
## Manufacturing and assets

| Feature | Odoo | ERPNext | Bagus ERP | Plan or note |
| --- | :-: | :-: | :-: | --- |
| BOM, routing, work orders, MRP, inspections | ✅ | ✅ | ✅ |  |
| Finite-capacity scheduling | ✅ | ✅ | ✅ | |
| Job cards and shop floor screen, downtime | ✅ | ✅ | ⬜ | 0.6 |
| Subcontracting, by-products, disassembly | ✅ | ✅ | ⬜ | 0.6 |
| Forecast and master production schedule | ✅ | ✅ | 🔶 | Demand forecast only; 0.6 |
| Engineering changes (PLM) | ✅ | 🔶 | ⬜ | 0.6 |
| Maintenance of equipment, repairs | ✅ | ✅ | ⬜ | IoT alarms open a ticket; 0.6 |
| Non-conformance, corrective action, procedures | 🔶 | ✅ | ⬜ | 0.6 |
| Fleet | ✅ | ✅ | ⬜ | 0.7 |
## People

| Feature | Odoo | ERPNext | Bagus ERP | Plan or note |
| --- | :-: | :-: | :-: | --- |
| Employees, attendance, leave, payroll | ✅ | ✅ | ✅ |  |
| THR, employee loans, extra pay components | 🔶 | ✅ | ⬜ | 0.7 |
| Shifts, overtime approval, leave allocation rules | ✅ | ✅ | 🔶 | Overtime hours only; 0.7 |
| Recruitment, onboarding, exit | ✅ | ✅ | ⬜ | 0.7 |
| Appraisals, training, skills | ✅ | ✅ | ⬜ | 0.7 |
| Employee self-service on the phone | ✅ | ✅ | 🔶 | Web pages fit a phone, no personal portal; 0.7 |
## Services, marketing, website

| Feature | Odoo | ERPNext | Bagus ERP | Plan or note |
| --- | :-: | :-: | :-: | --- |
| Projects, tasks, timesheets, tickets | ✅ | ✅ | ✅ |  |
| Service level agreements, warranty claims | ✅ | ✅ | ⬜ | 0.7 |
| Staff planning, appointments, field service | ✅ | 🔶 | ⬜ | 0.7 |
| Customer and supplier portal | ✅ | ✅ | ⬜ | 0.8 |
| Website, shop, blog, forum, e-learning, live chat | ✅ | 🔶 | ⬜ | 0.8: shop and portal. A site builder is not planned; connect one through the API |
| E-mail, SMS, social and event marketing, surveys | ✅ | 🔶 | ⬜ | 0.8: campaigns and surveys |
## Platform

| Feature | Odoo | ERPNext | Bagus ERP | Plan or note |
| --- | :-: | :-: | :-: | --- |
| Custom fields, custom types, approval rules, dashboards and reports by users | ✅ | ✅ | ✅ | Odoo: Studio |
| Sort, filter and group every list by column | ✅ | ✅ | ✅ | 0.2 |
| Saved views, calendar, print designer | ✅ | ✅ | ✅ | |
| User-built workflow automation | ✅ | ✅ | ✅ | Canvas with branches, loops, waiting, tasks for people, web services and incoming webhooks; see [Workflows](workflows.md) |
| Attachments and comments | ✅ | ✅ | ✅ |  |
| Document management, knowledge base, spreadsheets | ✅ | 🔶 | ⬜ | 0.8 |
| Team chat, telephone, WhatsApp | ✅ | 🔶 | ⬜ | 0.8: WhatsApp and chat through connectors |
| AI assistant | ✅ | ? | ✅ |  |
| IoT | ✅ | ? | ✅ | HTTP and MQTT |
| 3D warehouse | ? | ? | ✅ |  |
| REST, gRPC, live updates, webhooks, SDKs in five languages | 🔶 | 🔶 | ✅ |  |
| Marketplace of add-ons | ✅ | ✅ | ⬜ | 1.0: plugin catalogue |
| Country packs | ✅ | ✅ | 🔶 | Indonesia only |
## Sources and limits

- Odoo: the [list of apps](https://www.odoo.com/page/all-apps) and the 19.0 documentation index for [finance](https://www.odoo.com/documentation/19.0/applications/finance.html) and [supply chain](https://www.odoo.com/documentation/19.0/applications/inventory_and_mrp.html). Some Odoo features need the paid Enterprise edition; those pages do not say which.
- ERPNext: names of the document types in the public repositories [erpnext](https://github.com/frappe/erpnext) and [hrms](https://github.com/frappe/hrms), and their documentation. Only names were read. Both are GPL or similar, so no code was read or copied.
- Neither product was installed for this comparison. Where the sources were not specific, the marks rest on general knowledge and may be out of date. Corrections are welcome.
