<p align="center"><img src="assets/icon.png" width="96" alt="Bagus ERP"></p>

# Bagus ERP

A modular, open source ERP for .NET 10 and Blazor, with Indonesian accounting and tax built in. It covers finance, sales, purchasing, inventory, manufacturing, HR and payroll, and CRM and projects.

**English** · [Bahasa Indonesia](README.id.md)

![Executive dashboard](docs/images/dashboard-en.png)

> Version 1.2 builds on the completed plan, but it has no production users yet. Read [Progress.md](Progress.md) for what is tested and what is missing before you plan a production rollout. Tax values are starting values and need checking by a tax consultant.

## Install

One script per platform installs the latest release as a service, with the .NET runtime it needs, and checks the download against the checksum GitHub keeps for the release. Run the same script again to update; settings and data stay. Each has `--help`.

| Platform | Command |
| --- | --- |
| Linux (Ubuntu, Debian, Fedora, RHEL, openSUSE) | `curl -fsSL https://raw.githubusercontent.com/DotNetVibeCoderz/Vibe_ERP/main/Bagus.ERP/deploy/install/install-linux.sh \| sudo bash -s -- --with-postgres --domain erp.example.com` |
| macOS | `curl -fsSL https://raw.githubusercontent.com/DotNetVibeCoderz/Vibe_ERP/main/Bagus.ERP/deploy/install/install-macos.sh \| sudo bash -s -- --demo` |
| Windows (PowerShell as administrator) | `irm https://raw.githubusercontent.com/DotNetVibeCoderz/Vibe_ERP/main/Bagus.ERP/deploy/install/install-windows.ps1 -OutFile install-windows.ps1; .\install-windows.ps1 -Demo` |
| Docker Compose (any system with Docker) | `curl -fsSL https://raw.githubusercontent.com/DotNetVibeCoderz/Vibe_ERP/main/Bagus.ERP/deploy/install/install-docker.sh \| bash -s -- --domain erp.example.com` |
| Kubernetes (Helm) | `curl -fsSL https://raw.githubusercontent.com/DotNetVibeCoderz/Vibe_ERP/main/Bagus.ERP/deploy/install/install-kubernetes.sh \| bash -s -- --registry ghcr.io/my-org --domain erp.example.com --connection "Host=...;Database=bagus;..."` |

- `--demo` (`-Demo`) uses SQLite with sample data, to try it. For real use pick `--with-postgres` (Linux, macOS) or give an existing database with `--database PostgreSql|SqlServer|MySql --connection "..."`.
- On Linux, `--domain` sets up Caddy with HTTPS from Let's Encrypt; the name must point to the server. Without it the app listens on `127.0.0.1` only, because signing in needs HTTPS outside the server itself.
- The first start prints the password of `admin`. Details: [deployment](docs/en/deployment.md#install-scripts).

### Bagus Toolbox

A desktop app for looking after Bagus ERP servers, on this computer or over SSH: health check with a score, backup and restore (encrypted, checked), moving to a new server in one go, the log grouped by problem, security findings with fixes that show what they will do first, analysis by an AI model of your choice, and reports in PDF and Word. The same commands are in the `bagus` CLI.

| System | Installer in the [latest release](https://github.com/DotNetVibeCoderz/Vibe_ERP/releases/latest) |
| --- | --- |
| Windows | `bagus-toolbox-<version>-win-x64-setup.exe` (no administrator rights needed), or the portable zip |
| Ubuntu, Debian | `sudo apt install ./bagus-toolbox_<version>_amd64.deb` (also `arm64`) |
| Other Linux | `bagus-toolbox-<version>-linux-x64.tar.gz`, then `./install.sh` |
| macOS | `bagus-toolbox-<version>-osx-arm64.dmg` (Apple silicon) or `osx-x64` (Intel) |

![Bagus Toolbox](docs/images/toolbox-overview-en.png)

Details: [Bagus Toolbox](docs/en/toolbox.md).

## Try it from the source

You need the .NET 10 SDK. The demo uses SQLite, so there is nothing else to install.

```bash
dotnet run --project src/Host/BagusErp.Web --launch-profile demo
```

Open <http://localhost:5080> and sign in with one of these users. The password is `Demo12345!`.

| User | Role | Try this |
| --- | --- | --- |
| `admin` | Administrator | Everything |
| `direktur` | Director | Executive dashboard, large approvals |
| `finance` | Finance Manager | Approvals, closing a period |
| `akuntan` | Accountant | Invoices, payments, journals |
| `salesmgr`, `sales` | Sales | Quotations, orders, pipeline |
| `purchasing` | Purchasing | Requests, orders, vendor comparison |
| `gudang` | Warehouse | Receipts, deliveries, 3D warehouse |
| `produksi` | Production | Work orders, MRP |
| `hrd` | HR Manager | Attendance, leave, payroll |
| `kasir` | Cashier | Point of sale |
| `auditor` | Auditor | Reads everything, changes nothing |

The demo company sells office furniture and has twelve months of linked transactions.

## What it does

- **One document flow everywhere.** Draft, Submitted, Approved, Posted, Cancelled. Posting writes the journal and the stock movement in one database transaction. Corrections are reversing entries; financial records are never deleted.
- **Ready for Indonesia.** PPN with the 11/12 tax base, PPh 21 (TER and Article 17), PPh 23 and 4(2), BPJS, withholding slips, PPnBM, e-Faktur XML. Every rate has a start date, so old transactions keep their old rules.
- **An assistant that reads your files.** Kept chats, several AI models (OpenAI-compatible and Claude), pictures and documents in the question, answers with tables, code and media.
- **Paid online.** Payment links through Midtrans, Xendit, DOKU, Duitku or iPaymu, each confirmation checked before it is booked once.
- **Shops with a bad connection.** A till that sells offline and books every sale once when the connection is back.
- **Import and export.** Every master record type can be exported to and imported from Excel and CSV. Dashboards export to PDF and Excel.
- **Adaptable without code.** Custom fields, custom record types with formulas, approval rules, report designer, dashboard designer, print templates, saved views, translations, theme.
- **Adaptable with code.** [Plugins](docs/en/plugins.md) add records, rules, screens and endpoints without touching the core.
- **Open.** REST, gRPC, SignalR and signed webhooks, an OData feed for BI tools, a CLI, and clients for [.NET, JavaScript/TypeScript, Python, Go, Java and Rust](docs/en/api-and-sdks.md).
- **Optional extras.** AI assistant, questions about your documents, supplier invoices read into drafts, demand forecast, unusual transaction check, IoT telemetry over MQTT, 3D warehouse with VR, and a desktop app.
- **Sign-in your way.** Passwords with a second factor, passkeys, or single sign-on.
- **Your choice of infrastructure.** PostgreSQL, SQL Server, MySQL, MariaDB or SQLite (demo only). Optional cache with HybridCache or FusionCache, with or without Redis. Files on disk, S3, Azure Blob or Google Cloud Storage.

| | |
| --- | --- |
| ![Document](docs/images/document-en.png) Status trail, discussion, files and history on every document | ![Warehouse](docs/images/warehouse-en.png) 3D warehouse linked to live stock |
| ![Assistant](docs/images/assistant-en.png) Assistant that sees only what your role may see | ![Dark mode](docs/images/dark-dashboard.png) Dark mode |
| ![Point of sale](docs/images/pos-en.png) Point of sale | ![Pipeline](docs/images/pipeline-en.png) Sales pipeline |

<p align="center"><img src="docs/images/mobile-dashboard.png" width="220" alt="Dashboard on a phone"> <img src="docs/images/mobile-document.png" width="220" alt="Document on a phone"> <img src="docs/images/mobile-pos.png" width="220" alt="Point of sale on a phone"></p>

## Documentation

| For users | For administrators | For developers |
| --- | --- | --- |
| [Getting started](docs/en/getting-started.md) | [Administration](docs/en/administration.md), [workflows](docs/en/workflows.md) | [Architecture](docs/en/architecture.md) |
| [User guide](docs/en/user-guide.md) | [Configuration](docs/en/configuration.md) | [API and SDKs](docs/en/api-and-sdks.md), [developer tools](docs/en/developer-tools.md) |
| [Accounting and tax](docs/en/accounting-and-tax.md), [comparison with Odoo and ERPNext](docs/en/comparison.md) | [Deployment](docs/en/deployment.md), [Bagus Toolbox](docs/en/toolbox.md) | [Plugins](docs/en/plugins.md) |

[Roadmap](PLAN.md) · [Progress](Progress.md) · [Changelog](CHANGELOG.md) · [Contributing](CONTRIBUTING.md) · [Security](SECURITY.md)

## Start your own project

```bash
dotnet new install BagusErp.Templates
dotnet new bagus-host -n MyErp            # a headless ERP with REST API
dotnet new bagus-plugin -n Fleet          # a plugin
dotnet new bagus-integration -n NightlySync
dotnet new bagus-webhook -n Receiver
dotnet tool install -g BagusErp.Cli       # the bagus command
```

The packages are on [nuget.org](https://www.nuget.org/packages?q=BagusErp).

## Measured performance

One laptop running the web host, the PostgreSQL server and the load generator together. Eight users each ran 25 complete flows: order, delivery, invoice, journal.

| Step | p50 | p95 |
| --- | --- | --- |
| Post an invoice | 52 ms | 97 ms |
| Post a delivery | 61 ms | 227 ms |
| List 50 orders | 3 ms | 4 ms |
| Balance sheet | 7 ms | 24 ms |
| Executive dashboard, no cache / FusionCache | 39 ms / 1.4 ms | 53 ms / 11 ms |

About 60 posted documents per second, 290 MB of memory. Documents had one line each.

The same laptop with **300 simulated people**, who each act every 2 to 12 seconds. Documents have 50 lines from the same 200 items, so they compete for the same stock. Three minutes after a one-minute start, 85 calls per second, no errors:

| Step | p50 | p95 | Target p95 |
| --- | --- | --- | --- |
| Create an order | 25 ms | 57 ms | |
| Post a delivery | 58 ms | 164 ms | 500 ms |
| Post an invoice | 51 ms | 88 ms | 500 ms |
| Read an order | 4 ms | 10 ms | 200 ms |
| List 50 orders | 2 ms | 6 ms | 200 ms |
| Balance sheet | 15 ms | 29 ms | |

This goes over REST; it does not include 300 open browser screens. Repeat it with `dotnet run -c Release --project tests/BagusErp.Perf -- http://127.0.0.1:5080 office 300 240`, or `8 25` for the first table. Raise `RateLimit:ApiPerMinute` first.

## Licence and credit

Apache-2.0. See [LICENSE](LICENSE) and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). The design borrows ideas from ERPNext, Odoo and iDempiere; none of their code is used.

**Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.**
