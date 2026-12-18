# Changelog

The format follows [Keep a Changelog](https://keepachangelog.com), versions follow [Semantic Versioning](https://semver.org).

## [Unreleased]

## [1.2.0] - 2026-12-18

### Added
- Assistant chats are kept per user: new chat, a list of earlier chats, clear and delete. The thread and its drafts come back after a reload.
- Several AI models (`Ai:Models`): OpenAI-compatible services (OpenAI, Azure OpenAI, Ollama, DeepSeek, Gemini, OpenRouter) and Anthropic Claude, chosen per chat. `Ai:Model` keeps working.
- Pictures and documents in the chat, up to 10 per question. Documents are read once into Markdown with MarkItDotNet; for long ones only the pieces that match the question go to the model, which saves tokens.
- Answers render Markdown safely: tables, code with a copy button, pictures, video and audio players, links. Each answer has a Copy button; example prompts help on an empty chat; Enter sends and Shift+Enter starts a new line.
- REST: `/ai/models`, `/ai/sessions` (list, create, read, rename, model, clear, delete, ask with files), `/ai/messages/{id}/confirm`, `/ai/files/{id}`.
- MySQL 8.0+ and MariaDB 10.11+ as databases (`Database:Provider=MySql`), with their own migrations, through the MIT-licensed Microting.EntityFrameworkCore.MySql. CI runs the whole test suite on MySQL 8.4 and MariaDB 11.4.
- Bagus Toolbox and `bagus backup` back up and restore MySQL and MariaDB with `mysqldump`/`mariadb-dump`; the install scripts accept `--database MySql`.

### Changed
- The documentation screenshots are retaken by `tools/screenshots.py`; lists show sorting, grouping and column filters.

## [1.1.0] - 2026-12-18

### Added
- Payment links through Midtrans, Xendit, DOKU, Duitku and iPaymu: each is offered once its keys are set, and its confirmations are checked (signature, callback token, or asking the service back) before a payment is booked once.
- Marketing images for social media in Indonesian and English (`docs/marketing`).
- A Rust client (`sdk/rust`), with the same calls as the other SDKs; the crate is attached to each release.
- Install scripts for Linux (systemd, optional PostgreSQL and Caddy with HTTPS), macOS (launchd), Windows (a Windows service), Docker Compose and Kubernetes (Helm), tested on clean machines in CI.
- The web host and the worker run as a Windows service or a systemd unit when started as one.
- Bagus Toolbox, a desktop app for Windows, macOS and Linux that looks after Bagus ERP servers on this computer or over SSH: a health check with a score, encrypted and checked backups and restores, moving an installation to a new server, the log grouped by problem with bursts and attacks counted, security findings, fixes that show what they do before they run, analysis by an AI model through Microsoft.Extensions.AI (secrets masked, only known fixes), and reports in PDF and Word. Installers: a Windows setup, Debian packages, a tarball for other Linux and macOS disk images.
- The same server commands in the `bagus` CLI (`check`, `backup`, `restore`, `move`, `copy-data`, `logs`, `fix`, `ai`, `server`), drawn with Spectre.Console; the tables of the other commands too, when the output is a terminal.
- Refused sign-ins are logged with the address and the way in (web, API, second factor, passkey), so that attacks can be counted.

### Upgrade
- `PaymentLinkInfo` has a new optional `Token`; a confirmation with an amount of 0 is now acknowledged without booking. Plugins with their own `IPaymentGateway` keep working.

## [1.0.0] - 2026-12-18

### Added
- Questions about articles and stored documents with the sources named, and supplier invoices read into a checked draft (AI).
- An OData v4 feed for Power BI, Excel and other BI tools, signed in with Basic and an API client.
- Passkeys for signing in without a password.
- Bagus ERP Desktop for Windows, macOS and Linux: the warehouse in 3D with ThreeNet and live stock.
- A walk through the aisles of the 3D warehouse, and VR in browsers with a headset.
- Plugin updates: new tables and columns are created, and ordered steps run once. A plugin catalogue with checked downloads; the release carries the sample plugin and `plugins.json`.
- Google Cloud Storage for files.
- Sensor readings summed up per hour, with an hourly history and retention of raw readings.
- Right-to-left layout for languages added in `Localization:Cultures`.
- An Aspire app host for development and the documentation as a DocFX site.
- The reorder lab, which compares Q-learning with the reorder point (the reorder point wins).

### Fixed
- The notifications and user menus in the header did not open.
- Input buttons (calendar, choices) had no name for screen readers; an automated WCAG 2.1 AA check of 20 pages finds nothing now.
- The service level and survey reports counted days in UTC instead of the company's days.
- The local workflow designer could pick a port that another connection held.

### Not done
- MySQL and Oracle: their EF Core 10 providers are not under a permissive licence.
- Reinforcement learning for reorder points: it lost against the reorder point in every simulated demand pattern.

### Upgrade
- Migrations run at start. New tables: `passkeys`, `plugin_migrations`, `ai_document_chunks`, `reading_hours`.
- Raw sensor readings older than 30 days are deleted after they are summed up; set `Iot:KeepRawDays` to 0 to keep them.
- Opening the plugin catalogue calls the address in `Plugins:Catalog` (by default GitHub). Installing from it still needs `Plugins:AllowUpload` and, outside development, `Plugins:Trusted`.
- Behind a proxy that changes the host, set `Passkeys:Domain`.
- Style sheets use logical properties (`margin-inline-start` instead of `margin-left`); custom CSS that overrides them may need the same names.

## [0.8.0] - 2026-12-17

### Added
- Portal for customers and suppliers: invoices, orders and tickets of their own, documents as PDF, payment links, a web shop that makes sales orders, confirmation of purchase orders.
- E-mail campaigns to partners who accept newsletters, with a signed unsubscribe link; surveys with a public link and their results.
- A function that sends WhatsApp messages through the WhatsApp Business Cloud API.
- Stored documents and a knowledge base.
- The Java client is on Maven Central as `com.gravicode:bagus-erp` (0.6.0 onwards).

### Upgrade
- Migrations run at start. New columns: `Partner.Newsletter` (off for everyone), `Item.InShop`, `User.PartnerId`, `PurchaseOrder.SupplierConfirmedOn`.
- A role *Customer portal* is added to new databases; in an existing one, make a role with the permission `portal.use`.
- New built-in types: `articles`, `documents`, `campaigns`, `surveys`, `survey-responses`. A custom entity with one of these keys must be renamed before upgrading.
- Set `App:BaseUrl` so links in campaign mails and surveys point to the server.

## [0.7.0] - 2026-12-17

### Added
- Rest of supply chain: barcode screen for counting stock, drop shipping, subcontracting, job cards and a shop floor screen, engineering changes, master production schedule.
- People: pay components, THR, employee loans, shifts, overtime that needs approval, leave carry-over, recruitment, onboarding and exit checklists, appraisals, training and skills, a self-service page for employees.
- Service: service levels on tickets, appointments, service visits, planned hours per person, warranties from deliveries.
- Vehicles and their costs, rentals, electronic signatures through a link.

### Fixed
- The Visual Studio window could load twice at once and break its lists.
- The table headings on the signing page are translated.

### Upgrade
- Migrations run at start.
- New account 1250 `employee-loan`; add it in an existing installation before lending to employees.
- Give existing roles the permission `hr.self.use` for the self-service page, and enter user names on employees.
- New built-in types: `rentals`, `vehicles`, `vehicle-costs`, `warranties`, `appointments`, `service-levels`, `service-visits`, `shifts`, `job-cards`, `engineering-changes`, `signature-requests` and others. A custom entity made in the designer with one of these keys must be renamed before upgrading.
- `PayrollInput` has a new optional `OtherIncome`; a localization package with its own calculator must add it to the taxable gross.

## [0.6.0] - 2026-12-17

### Added
- Batches with expiry dates, issued first expired first out; expired batches are not sold.
- Several units per item, item variants made from attribute lists.
- Stock reservations for sales orders (parameter `sales.reserve-stock`), stock free to promise, pick and put-away lists along the storage bins, carriers and tracking numbers.
- Quotation comparison; returns and price variance in the vendor evaluation.
- By-products and disassembly on work orders.
- Equipment maintenance with drafted preventive orders, and non-conformances opened by failed inspections.

### Fixed
- The desktop gallery test could hang on CI runners while the headless renderer captured a frame.

### Upgrade
- Migrations run at start. The parameter `sales.reserve-stock` is off; turn it on to reserve stock.
- `IStockLedger` has `ReserveAsync` and `ReleaseAsync`, and `IStockQueries` has `BinsAsync`; `StockRequest`, `ItemInfo` and `TradeLine` have new optional members.

## [0.5.0] - 2026-12-17

### Added
- Cost centers on documents, journal lines, employees and budgets, and a profit and loss per cost center. An account can insist on one.
- Recurring documents of any type, also as subscriptions; revenue and cost spread over months.
- Payment terms with instalments, e-mailed reminders of late invoices, and payment requests with a public page and signed confirmations.
- Bank rules for statement lines no journal explains, and a list of outgoing payments for the bank.
- Loans with an instalment schedule, bank guarantees, a shareholder register.
- Cash advances and expense claims.
- Promotions and coupons, sales contracts, bundles, sales territories and targets, cashier shifts.

### Fixed
- A draft bank statement held the journals it matched, so a corrected statement could not use them.

### Upgrade
- Migrations run at start.
- New accounts with these system keys, to add in an existing installation: 1240 `employee-advance`, 1430 `prepaid-expense`, 2350 `employee-payable`, 2410 `deferred-revenue`, 6250 `cash-over-short`, 7210 `interest-expense`; and set `loan-payable` on 2510.
- `ILedger` has a new member `BaseCurrencyAsync`; `OpenItemRequest`, `PostingLine` and `PostingRequest` have new optional parameters. Plugins that implement `ILedger` themselves must add it.

## [0.4.0] - 2026-12-17

### Added
- Finance: revaluation of open foreign balances, journals that reverse themselves, withholding slips with a file for Coretax, PPnBM, consolidated statements with proposed eliminations.
- PPh 21 for employees without NPWP or NIK; PTKP as dated parameters.
- Serial numbers, landed cost, and a production schedule over the real hours of each work center.
- Sales commission per salesperson, earned on the invoice or on its payment.
- A till that keeps selling without a connection.
- Print templates with a designer and a live preview, amounts in words, and a PDF of every document (`GET /api/v1/{type}/{id}/pdf`). Workflow e-mails can attach it.
- Saved list views, private or shared, and a calendar for every list with a date.

### Fixed
- `bagus workflow design` could fail to start when the port it chose was taken.
- Leaving a page with charts could end the session of the browser tab.
- A line property named `DocumentId` in a module or plugin was silently overwritten. It is now refused at start.

### Upgrade
- Migrations run at start.
- New installations have the accounts 2240 (`luxury-tax-payable`), 2340 (`commission-payable`), 6235 (`commission-expense`) and 7120 (`fx-unrealised`). In an existing one, add them with these system keys before you use PPnBM or commission. Without 7120, revaluation uses the account for exchange differences.
- Payroll now withholds 20% more PPh 21 from employees without NPWP or NIK. Fill in **Tax id** before the next run.

## [0.3.0] - 2026-12-17

### Added
- [Workflows](docs/en/workflows.md): a canvas with branches, parallel paths, loops, waiting, tasks for people with reminders and escalation, web services through connections, incoming webhooks and an AI step. Try without effects, follow runs, continue failed ones. Six ready-made workflows.
- Functions: business logic of modules and plugins for workflows, the API, the assistant and other plugins.
- Web parts on dashboards, page zones, and plugin upload with rollback (off by default).
- [Developer tools](docs/en/developer-tools.md): project templates in five languages, `bagus new`, `dev`, `plugin`, `workflow` and `events`, the package `BagusErp.Testing`, F5 debugging of plugins.
- Bagus App Generator, a code editor with the assistant Jack, for Windows, macOS and Linux.
- Custom Development Gallery for the web and the desktop.
- Extensions for VS Code and Visual Studio 2026.
- A developer page with site health, events and everything that can be extended; API clients with their own permissions.
- A manager per user.

### Changed
- Creating, changing and deactivating master data now publishes events. A webhook for `*` therefore receives them as well.
- The clients say "Too many sign-ins" instead of "Check the credentials" when the server limits sign-ins.
- The API takes the language from `Accept-Language` by language, so `en` and `en-GB` work. Before, anything but `en-US` gave Indonesian.

### Upgrade
- Migrations run at start. Secrets of connections are protected with the keys in `DataProtection:Path`; keep backing them up.

## [0.2.0] - 2026-12-17

### Added
- Every list: sort, filter and group by column, page size, continuous scrolling. The API has the same filter conditions and a `groups` call; exports follow the filters.
- Sales returns, credit notes, purchase returns and debit notes.
- Second factor at sign-in (authenticator app and recovery codes), and single sign-on with OpenID Connect.
- E-mail for notifications and scheduled reports.
- Time zone per company.
- ClamAV check of uploads.
- [Comparison with Odoo and ERPNext](docs/en/comparison.md), and a roadmap drawn from it.

### Changed
- Posting documents with many lines holds its locks much shorter. With 300 people and 50-line deliveries the 95th percentile went from 24.6 s, with errors, to 0.16 s.

### Fixed
- "Today" was the UTC date, so new documents got yesterday's date between 00:00 and 07:00 WIB.
- S3-compatible servers such as Ceph refused uploads.
- With FusionCache and Redis, a node that had just started could miss a change made on another node.

### Upgrade
- Migrations run at start. Back up `DataProtection:Path` as well: it now also protects the secrets of the second factor.

## [0.1.0] - 2026-12-17

First version: kernel, finance, sales, purchasing, inventory, manufacturing, HR, CRM, Indonesian localization, web application, REST, gRPC, SignalR, webhooks, AI assistant, IoT, 3D warehouse, optional caching, plugins, SDKs for five languages, CLI and templates.
