# Progress · Perkembangan

Last update · Pembaruan terakhir: 2026-12-18. Version 1.0.0.

Add a row to the log at the bottom when work lands, and move items between the tables. Tambahkan baris log saat pekerjaan selesai.

## Works and is tested · Berfungsi dan teruji

| Area | What · Apa | Checked by · Diperiksa dengan |
| --- | --- | --- |
| Lists | Sort, filter, group and page per column, continuous scrolling, export with the same filter | Tests on three databases, browser test |
| Sign-in | Second factor, recovery codes, OIDC, lockout | Host tests with a fake provider; second factor also in the browser |
| E-mail, schedules | Notifications and scheduled reports over SMTP | Fake server; Mailpit in CI |
| File storage | Disk, S3, Azure; ClamAV check | Azure Blob Storage, a Ceph server; Versity S3 Gateway, Azurite and ClamAV in CI |
| Containers | Images build, Compose starts and answers | CI |
| Kernel | Document lifecycle, approval, numbering without gaps, concurrency, audit chain, outbox, tenant and company isolation | Flow tests |
| Finance | Journals, receivables, payables, payments, exchange differences, assets, budgets, bank statements, period closing, statements | Flow tests, books reconcile on sample data |
| Sales, purchasing | Returns, credit and debit notes; quotation to cash, requisition to pay, three-way match, price lists, point of sale | Flow tests |
| Inventory | Average and FIFO cost, batches, transfers, counts, no negative stock under concurrent posting | Flow tests |
| Deeper finance (0.4) | Revaluation, reversing journals, slips, PPnBM, eliminations, PPh 21 surcharge | `FinanceDeepTests` |
| Serial numbers, landed cost, schedule | | `StockDeepTests` |
| Commission, offline till | Earned once, taken back by a credit note; a sale sent twice is booked once | `CommissionTests`, browser test with the network cut and the page reloaded |
| Finance and sales (0.5) | Cost centers, recurring documents, deferrals, instalments, reminders, payment links, bank rules, loans, expense claims, promotions, contracts, bundles, territories, targets, cashier shifts | One test class each (`DimensionTests` … `ShiftTests`); every new form opened in the browser |
| Supply chain (0.6) | Batches and expiry, units, variants, reservations, pick and put-away lists, quotation comparison, by-products, disassembly, maintenance, non-conformances | `BatchTests` … `ByProductTests` |
| People and service (0.7) | Payroll extras, recruitment to exit, appraisals, training, self-service, service levels, appointments, visits, warranties, vehicles, rentals, signatures | `PayTests` … `SignatureTests` (signing over HTTP); browser check of signing, My page and all new forms |
| Platform (1.0) | OData, passkeys, plugin updates and catalogue, hourly sensor history, Google Cloud Storage, right-to-left layout | `ODataTests` over HTTP with Basic; passkeys added and used in Chromium's virtual authenticator; `PluginMigrationTests`, `PluginCatalogTests`, `IotHistoryTests`; GCS against an emulator; an automated WCAG 2.1 AA check (axe) of 20 pages finds nothing |
| Outside the company (0.8) | Portal, web shop, campaigns, unsubscribe, surveys, WhatsApp, documents, knowledge base | `PortalTests` (a partner sees nothing of another), `MarketingTests`, `SurveyTests` over HTTP; browser check as the demo user `pelanggan` |
| Print templates, PDF, views, calendar | Values cannot carry markup, endless templates stop | `PresentationTests`, browser test |
| Manufacturing | BOM, routing, work orders, MRP, quality | Flow tests |
| HR, CRM | Attendance, leave, payroll with PPh 21 and BPJS; leads, projects, timesheets, tickets | Unit and flow tests |
| Import and export | Excel and CSV for every master type; dashboards and reports to PDF and Excel | Test over every type |
| Cache | None, Hybrid, Fusion, each with and without Redis protocol | Tests with an embedded Garnet server |
| Databases | PostgreSQL 17, SQL Server LocalDB, SQLite | Same suite on each: 299 tests, 290 passed, 9 skipped (they need outside services or a model key) |
| AI | Assistant with tools, permission limits, draft only after confirmation; questions about documents; reading supplier invoices | 4 live tests against gpt-5-mini; a live run found Indonesian prices read as decimals, now fixed |
| API | REST, gRPC, SignalR, webhooks, idempotency, CSRF guard | Host tests |
| IoT | HTTP and MQTT, alarm opens a ticket | Test with a real MQTT broker in process |
| Plugins | Loading, tables, events, refusal of unknown files | Host tests, template tried end to end |
| Web | All pages in both languages, dark mode, phone width | Browser test 20/20; all 46 "new" forms open without errors |
| SDKs, CLI | .NET, JS/TS, Python, Go, Java, Rust | JS, Python, Go, Java and Rust each have a round trip test against a live server. .NET is exercised by the CLI and the performance tool |
| Install scripts | Linux, macOS, Windows, Docker, Kubernetes | Linux (with PostgreSQL, then an update and removal), macOS and Windows (demo) run on clean CI machines; Docker starts the compose stack in CI; Kubernetes not run against a cluster |
| Bagus Toolbox | Check, backup and restore, move, log, fixes, AI analysis, reports; desktop and CLI | Unit tests with a real installation folder and SQLite (backup with and without a password, changed file refused, fixes run); a headless window test of every page in both languages; in CI the CLI checks, backs up and restores real installations on Linux (PostgreSQL, also over SSH), macOS and Windows; each installer is built, installed, started and removed on its system |
| Templates | 20 templates in five languages | Every one created, built and run by `tests/templates.py` |
| Worker | Delivers events when the web host has none | Tried with a webhook |

## Present but not proven · Ada tetapi belum terbukti

| What · Apa | Missing · Yang kurang |
| --- | --- |
| Tax rates, PPh 21 tables, BPJS | Review by a tax consultant |
| e-Faktur and BPU (withholding slip) XML | Check against the official DJP schema, import into Coretax |
| AWS S3 itself, real identity providers (Entra ID, Google), real mail servers | Only compatible servers and fakes were used |
| systemd unit | Never run |
| Helm chart | `helm lint` and render only |
| Electronic signatures | Not a certified signature (PSrE); nobody checked them against legal requirements |
| Payment services: Midtrans, Xendit, DOKU, Duitku, iPaymu | Tested against fakes built from their documentation (`GatewayTests`); not run against their sandboxes, no real payment made |
| Desktop application | Tried on Windows with the demo server; macOS and Linux only built |
| VR in the 3D warehouse | No headset was tried; the walk through the aisles was |
| Aspire app host | Built, not run (no Docker on the build machine) |
| Google Cloud Storage | Against an emulator only; signed links need a real bucket and were not tried |
| OData | Tested over HTTP; Power BI and Excel were not tried |
| Passkeys | Chromium's virtual authenticator only; no phone or security key was tried |
| Right-to-left | Layout checked in Arabic without translations |
| Accessibility | Automated check only (axe, WCAG 2.1 AA); no manual audit or screen reader test |
| WhatsApp | Tested against a fake server shaped like the Cloud API; never sent through Meta |
| E-mail campaigns | Tested with a fake mail sender; no bounce handling, and a large list goes out in one posting |
| Payment reminders | Tested with a fake mail sender; the wording has not been checked with customers |
| Offline till on real tablets and receipt printers | Only Chromium on Windows was tried |
| Performance | 300 simulated people meet the targets, but on one laptop that also ran the database and the load, with a small database and over REST. Screens hold a live connection each; 300 open browsers were not tried |

## Not built · Belum dibuat

From `solution-design.md` or the brief · Dari desain atau brief:

- Attribute-based rules beyond company, branch, field and amount
- MySQL and MariaDB: done in 1.2.0, through Microting.EntityFrameworkCore.MySql (MIT); tested in CI on MySQL 8.4 and MariaDB 11.4
- Oracle: not planned, see [the decisions](docs/en/architecture.md#decisions)
- Offline use beyond the till
- Accounting dimensions beyond cost centers, bank-specific payment files, restaurant tables, loyalty in the core
- Average rates and a translation reserve in consolidation; public holidays in the production schedule; PDF files from own print templates (they print through the browser)
- A separate time-series database: readings are summed up per hour instead; reinforcement learning lost in the reorder lab
- Rust in the server: not needed so far, see [the decisions](docs/en/architecture.md#decisions). Rust is supported as a client

### Custom Development Support · Dukungan pengembangan kustom (0.3)

Templates, extension points, the developer CLI, Bagus App Generator and the workflow designer the gallery and the editor extensions exist. Details in [PLAN.md](PLAN.md#03-custom-development-support--dukungan-pengembangan-kustom). Templat, titik ekstensi, CLI, Bagus App Generator, perancang alur kerja, galeri, dan ekstensi editor sudah ada.

| Part · Bagian | State |
| --- | --- |
| Templates in five languages, for independent solutions and for modules (web part, function, page, workflow) | ✅ Created, built and run against a demo host by `tests/templates.py` |
| Extension points for widgets, page zones, functions and workflow steps | ✅ Covered by `ExtendingTests` |
| Custom Development Gallery, web (Blazor) and desktop (Avalonia) | ✅ 26 samples taken from templates, sample projects and ready-made workflows; search, categories, code, zip, trying on a site. Tests for the catalogue (every call to try runs on a site), the web pages and the desktop window, with screenshots in both languages and themes |
| Bagus App Generator (BagusAppGen) with *Jack - The Code Bender* | 🔶 Runs on Windows; 28 tests, live runs with Claude, Azure OpenAI and DeepSeek. Packages for Windows, Linux and macOS in the release; the windows are also tested on Linux in CI. Not yet: started on a real macOS or Linux desktop; the macOS package is not signed |
| Visual workflow designer (like Nintex, K2, n8n) for web, VS Code and Visual Studio | 🔶 Web canvas, graph engine (branches, parallel, loops, waiting, sub-workflows), tasks for people with reminders and escalation, connections, incoming webhooks, AI step, try with sample results, run view, six ready-made workflows, `bagus workflow design`, Bagus App Generator. Tasks for a user's manager, runs per record on record pages. 26 tests, among them 300 runs that wait for the same moment and continue in 2.9 s on SQLite, and a browser check of the purchase approval from start to the second task. Not yet: the canvas inside Visual Studio itself |
| VS Code extension | 🔶 Sites, data browser with editable records, functions, workflow designer (the canvas of the web app), events with retry, plugins, project commands, debugging a plugin, snippets, suggestions, schemas and rule warnings. 13 tests in a real VS Code against the demo; screenshots checked. [On the Marketplace](https://marketplace.visualstudio.com/items?itemName=GravicodeStudios.bagus-erp). Not yet: a check of debugging with the C# extension |
| Visual Studio extension | 🔶 Tool window with the site, data, functions, workflows, events and plugins; commands for the workflow designer, sending workflows and records, F5 debugging through a launch profile (`Plugins:Dev`), deployment and new projects. 6 tests against a demo ERP. Not yet: tried inside Visual Studio (the silent installer refuses VisualStudio.Extensibility packages for the experimental instance), published on the Marketplace |

### Compared with Odoo and ERPNext · Dibanding Odoo dan ERPNext (0.5 - 0.8)

Full table · Tabel lengkap: [English](docs/en/comparison.md), [Indonesia](docs/id/comparison.md).

| Area | Missing · Belum ada |
| --- | --- |
| Finance | Accounting dimensions beyond cost centers, bank-specific files |
| Sales | Loyalty in the core, restaurant |
| Supply chain | Packing step, consignment |
| Production | Procedures (documents of how work is done) |
| People | Mobile app of its own (the web pages fit a phone) |
| Services | Working-hour calendars for service levels |
| Outside | Website builder, blog, forum, SMS, events, live chat |

## Published · Sudah diterbitkan

NuGet packages on nuget.org through GitHub Actions, the Go module through its tag, and the VS Code extension on the Marketplace. The host, the SDKs, the gallery, Bagus App Generator and both editor extensions are files of the [GitHub release](https://github.com/DotNetVibeCoderz/Vibe_ERP/releases/tag/bagus-erp-v1.2.0). From 0.6.0 the Python client is on [PyPI](https://pypi.org/project/bagus-erp/) and the JavaScript client on [npm](https://www.npmjs.com/package/bagus-erp), both as `bagus-erp`. The Java client is on [Maven Central](https://central.sonatype.com/artifact/com.gravicode/bagus-erp) as `com.gravicode:bagus-erp` from 0.6.0. Not on a container registry.

## Log

| Date | Change |
| --- | --- |
| 2026-12-18 | 1.2.0: the assistant keeps chats, works with several models and reads pictures and documents; MySQL and MariaDB as databases. Testing on MySQL found that InnoDB's REPEATABLE READ let two postings take the same stock and that JSON_TABLE in a subquery could fail; both fixed |
| 2026-12-18 | 1.1.0: payment gateways, the Rust client, install scripts and Bagus Toolbox. CI on clean machines found that the macOS install script could hang while making a random password, and that the toolbox read the root-only settings of a Linux service as empty; both fixed |
| 2026-12-18 | 1.0.0: platform. The audit found that the header menus never opened, a live model read Indonesian prices wrongly, and two reports counted UTC days; all fixed. The run of CI at midnight WIB showed date-based tests that use two different todays |
| 2026-12-17 | 0.8.0: outside the company. The portal is checked as a partner: their own documents only, 404 for another partner, 403 for the inside API |
| 2026-12-17 | 0.7.0: people and service. A new test file had overwritten the storage and mail tests with the same name; the count of tests showed it and they are back |
| 2026-12-17 | 0.6.0: supply chain and maintenance. The desktop gallery test hung on CI runners while capturing a frame; it now captures only when pictures are asked for |
| 2026-12-17 | 0.5.0: finance and sales from the comparison. Writing the bank rules showed that a draft bank statement held the journals it matched; drafts now hold nothing |
| 2026-12-17 | 0.4.0: deeper finance, stock and production, commission, offline till, print templates, views and calendar. The commission test showed that EF overwrites a line property named `DocumentId`; the kernel now refuses that name |
| 2026-12-17 | 0.3.0: custom development support. Functions, web parts, workflows with a canvas, templates in five languages, testing package, Bagus App Generator, gallery, VS Code and Visual Studio extensions. A test with 300 waiting workflows exposed a clock that handled only 200 per half minute, now fixed |
| 2026-12-17 | 0.2.0: lists per column, returns, second factor, OIDC, e-mail, time zones, antivirus. The load test exposed long lock times in stock posting, now fixed. Comparison with Odoo and ERPNext |
| 2026-12-17 | 0.1.0 published on nuget.org and GitHub, source moved to the Vibe_ERP repository |
| 2026-12-16 | First release: everything above. Live updates now work with several nodes. EF model cache separates hosts with different modules |
