# Progress · Perkembangan

Last update · Pembaruan terakhir: 2026-12-16. Version 0.1.0.

Add a row to the log at the bottom when work lands, and move items between the tables. Tambahkan baris log saat pekerjaan selesai.

## Works and is tested · Berfungsi dan teruji

| Area | What · Apa | Checked by · Diperiksa dengan |
| --- | --- | --- |
| Kernel | Document lifecycle, approval, numbering without gaps, concurrency, audit chain, outbox, tenant and company isolation | Flow tests |
| Finance | Journals, receivables, payables, payments, exchange differences, assets, budgets, bank statements, period closing, statements | Flow tests, books reconcile on sample data |
| Sales, purchasing | Quotation to cash, requisition to pay, three-way match, price lists, point of sale | Flow tests |
| Inventory | Average and FIFO cost, batches, transfers, counts, no negative stock under concurrent posting | Flow tests |
| Manufacturing | BOM, routing, work orders, MRP, quality | Flow tests |
| HR, CRM | Attendance, leave, payroll with PPh 21 and BPJS; leads, projects, timesheets, tickets | Unit and flow tests |
| Import and export | Excel and CSV for every master type; dashboards and reports to PDF and Excel | Test over every type |
| Cache | None, Hybrid, Fusion, each with and without Redis protocol | Tests with an embedded Garnet server |
| Databases | PostgreSQL 17, SQL Server LocalDB, SQLite | Same suite on each: 125 tests, 122 passed, 3 skipped |
| AI | Assistant with tools, permission limits, draft only after confirmation | 3 live tests against gpt-5-mini |
| API | REST, gRPC, SignalR, webhooks, idempotency, CSRF guard | Host tests |
| IoT | HTTP and MQTT, alarm opens a ticket | Test with a real MQTT broker in process |
| Plugins | Loading, tables, events, refusal of unknown files | Host tests, template tried end to end |
| Web | All pages in both languages, dark mode, phone width | Browser test 14/14; all 46 "new" forms open without errors |
| SDKs, CLI | .NET, JS/TS, Python, Go, Java | JS, Python, Go and Java each have a round trip test against a live server. .NET is exercised by the CLI and the performance tool |
| Templates | Four templates | Installed from the package, built and run |
| Worker | Delivers events when the web host has none | Tried with a webhook |

## Present but not proven · Ada tetapi belum terbukti

| What · Apa | Missing · Yang kurang |
| --- | --- |
| Tax rates, PPh 21 tables, BPJS | Review by a tax consultant |
| e-Faktur XML | Check against the official DJP schema, import into Coretax |
| S3 and Azure storage | Never run against a service |
| Docker, Compose, systemd, CI workflow | Never run; no Docker on the build machine. YAML parses |
| Helm chart | `helm lint` and render only |
| Performance | One laptop, 8 users, one-line documents. The 300 users per node target is not tested |
| Accessibility | Keyboard and contrast considered, no WCAG audit |

## Not built · Belum dibuat

From `solution-design.md` or the brief · Dari desain atau brief:

- Returns and credit notes, sales commission, landed cost, serial numbers, production scheduling
- Revaluation of open foreign balances, consolidation eliminations, withholding slips, PPnBM
- OIDC, multi-factor sign-in, passkeys; attribute-based rules beyond company, branch, field and amount
- MySQL and Oracle, Google Cloud Storage, OData, scheduled and e-mailed reports
- Offline use (PWA), calendar view, saved list views, print template designer, right-to-left layout
- Document search with RAG, reinforcement learning, time-series database, WebXR
- Desktop application with ThreeNet. 3D exists on the web only, with Three.js
- Antivirus check of uploads, time zones other than WIB, Aspire app host, DocFX site
- Rust: not needed so far, see [the decisions](docs/en/architecture.md#decisions)

## Not published · Belum diterbitkan

31 NuGet packages build locally with icon and README. Nothing has been pushed to nuget.org, npm, PyPI, Maven Central or a container registry.

## Log

| Date | Change |
| --- | --- |
| 2026-12-16 | First release: everything above. Live updates now work with several nodes. EF model cache separates hosts with different modules |
