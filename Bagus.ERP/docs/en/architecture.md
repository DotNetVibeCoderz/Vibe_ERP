# Architecture

Bagus ERP is a modular monolith: one process and one database, divided into modules with enforced borders.

```mermaid
flowchart TB
  subgraph Channels
    UI[Blazor screens] --- REST --- gRPC --- CLI[CLI and SDKs]
  end
  Channels --> Kernel
  subgraph Modules
    Finance --- Sales --- Purchasing --- Inventory --- Manufacturing --- Hr --- Crm
  end
  Kernel[Kernel: documents, metadata, permissions, audit, outbox, reports] --> Modules
  Modules -- "Contracts only" --> Modules
  Kernel --> DB[(PostgreSQL / SQL Server / SQLite)]
  Kernel --> Outbox[[Outbox]]
  Outbox --> Worker[Worker: handlers, webhooks]
  Outbox --> Live[Live updates]
  Ext[Extensions: AI, IoT, 3D] --> Kernel
```

| Folder | Contents |
| --- | --- |
| `src/Kernel` | `Abstractions` (what modules and plugins see) and `Kernel` (how it works) |
| `src/Modules/{Name}` | The module, and its `Contracts` for others |
| `src/Localization` | Indonesian tax and payroll |
| `src/Extensions` | AI, IoT, 3D. Nothing depends on them |
| `src/Providers` | Databases, cache, file storage |
| `src/Host` | `Web`, `Worker`, shared `Hosting` and `Composition` (module list, sample data) |
| `sdk`, `tools`, `templates`, `samples` | Clients, CLI, `dotnet new` templates, example plugin |
| `tests` | Tests, browser test, performance tool |

## How a document is posted

1. A screen, REST or gRPC calls `DocumentService`. It checks the permission, company, status and version.
2. One database transaction starts. The document's handler runs its rules and calls other modules through their contracts: `ILedger` writes the journal, the inventory service writes stock movements under a lock.
3. In the same transaction the audit entry and the event in the outbox are written. If anything fails, nothing is saved.
4. After the commit the worker takes the event from the outbox, runs the handlers and calls the webhooks. Each web node also follows the outbox to refresh live screens.

## Metadata

`[ErpType]` and `[Field]` describe a record once. From them come the table, list, form, REST endpoints, OpenAPI, permissions, import, export and report source. Journals, stock and tax are ordinary tested code, not metadata.

## Decisions

Where the build differs from [solution-design.md](https://github.com/DotNetVibeCoderz/Vibe_ERP/blob/main/Bagus.ERP/solution-design.md), this is why.

| Decision | Reason |
| --- | --- |
| Two projects per module instead of five | The border that matters is between modules, and it is tested. Layers inside a module are folders |
| One `DbContext` for all modules | Posting spans modules and must be one transaction |
| Application services and a small outbox instead of Mediator and Wolverine | Every channel already shares the services. The outbox needs about 100 lines and no broker |
| Blazor Interactive Server instead of Auto | One way to load data and one place for permissions. Cost: a live connection per user, no offline use |
| EF Core queries instead of Dapper for reports | Tenant and company filters apply automatically. Reports measure well below the target |
| Cookie, bearer token and client credentials instead of OpenIddict | Enough for one installation. People can sign in through an external OIDC provider; Bagus ERP is not a provider itself |
| Stock balances are locked together, in one fixed order, at the start of posting | With one lock per line, 300 people sharing 200 items waited up to 30 seconds. See [Progress.md](https://github.com/DotNetVibeCoderz/Vibe_ERP/blob/main/Bagus.ERP/Progress.md) |
| Extra services speak plain protocols (SMTP, ClamAV INSTREAM, OIDC) | No vendor SDK in the kernel; tests use small fakes, CI uses the real programs |
| MigraDoc and PDFsharp **6.2** | MIT licence. Later versions changed to AGPL, so do not upgrade |
| Ids from `SequentialId` | UUIDv7 that always increases within a process. FIFO layers and cursors rely on the order |
| SQL Server stores ids as `binary(16)` | It sorts `uniqueidentifier` by its last bytes, which would lose the time order |
| Split queries | Documents with lines otherwise multiply rows |
| The API refuses unknown and system fields | A typo or an attempt to set `companyId` is reported, not ignored |
| Every web node reads the outbox for live updates | Works with any number of nodes and a separate worker, without Redis |
| Cache is optional and wraps `HybridCache` | FusionCache, HybridCache and Redis are a setting, not a code change |
| Workflows save their state after every call to the outside | When a later step fails, an e-mail or web request is not repeated. The price is one more write per call |
| A workflow runs with the current rights of the person who published it, or of the person who starts it by hand | It can never do more than a person could, and losing a right takes effect at once |
| One workflow canvas, plain JavaScript without a framework | The web app, the CLI, Bagus App Generator and VS Code show the same files |
| Workflows may call only listed connections with public https addresses | Otherwise anyone who designs workflows could reach the inner network |
| The gallery shows files from templates and sample projects, not its own copies | What it shows is built and tested with each version |
| The Visual Studio extension runs out of process and opens the canvas in the browser | Remote UI cannot host a web view. A problem in the extension cannot stop Visual Studio |
| Print templates use Scriban and are shown in a frame without scripts | BSD licence, no access to .NET objects, limits on loops and output. Values are encoded before the template sees them |
| The PDF of a document has the standard layout; own templates print through the browser | Turning free HTML into PDF on the server needs a browser engine or a library with a licence that does not fit |
| The offline till is a static page, not Blazor | Interactive Server needs a connection. The till writes a sale to the device first; the key of the sale makes sending it twice harmless |
| Revaluation of foreign balances is taken back the next day | A later payment then shows the whole realised difference, and no invoice needs a second rate |
| Commission runs and revaluations make their own lines, and again when posting | What was drafted must still be true at that moment; otherwise the user is asked to save again |
| Deferred parts and loan instalments are posted with the document, dated at the end of their month | Nothing has to run each month, and cancelling the document takes back every part |
| Recurring documents copy the fields a user could type, and run with today's rights of the person who set them up | A copy is never more than that person could make by hand; when it fails, the schedule stops instead of skipping a month |
| An invoice with instalments has one open item per instalment | Agings and reminders see each due date; a credit settles the last instalment first |
| Payment confirmations are signed with a shared secret; providers come as plugins | No provider could be tested without an account; the signature keeps the public endpoint safe |
| Stock reservations are switched on per company | Turning them on everywhere would refuse deliveries that worked before |
| A variant is an ordinary item that names its original | Every report, price list and document works with variants without change |
| The barcode screen, the till and the signing page are plain pages | They work on a phone without the live connection of Blazor, and the signing page without signing in |
| A signature stores a hash of the document as the signer saw it | Proves what was signed without keeping a copy; a changed document cannot be signed with an old link |
| The portal is a service in the composition layer | It reads several modules for one partner; the modules stay unaware of it, and its queries never leave that partner |
| Survey and unsubscribe pages are public with a token | People outside answer without an account; an unsubscribe link is signed so nobody can take someone else off the list |
| MySQL and MariaDB through Microting's provider; no Oracle | Microting.EntityFrameworkCore.MySql (MIT), the continuation of Pomelo, supports EF Core 10 and both servers. Oracle's own providers are GPL-2.0 (MySQL) or under Oracle's terms; Bagus ERP uses permissive licences only |
| Reorder points stay a formula | In the reorder lab (`tools/BagusErp.ReorderLab`) tabular Q-learning cost 43-72% more than the reorder point with safety stock in all four demand patterns, with lower fill rates |
| Sensor history is summed up per hour in the same database | Keeps tables small and works on every provider; TimescaleDB would need the time in the primary key of the readings |
| Document questions find pieces by their words (BM25) | No embedding service is needed and every database works; the model answers only from the pieces found, which the user may read |
| Passkeys through Fido2NetLib | WebAuthn verification is easy to get wrong; a maintained library (MIT) does it. Options travel sealed with the answer, so no state is kept |
| No Rust in the server | Nothing measured needed it; EF Core and the database take most of the time. Rust is supported as a client (`sdk/rust`) |

## Tests

```bash
dotnet run --project tests/BagusErp.Tests                                   # all, on SQLite
dotnet run --project tests/BagusErp.Tests -- -class "*FlowTests"            # one class
dotnet run --project tests/BagusErp.Tests -- -method "*Order_to_cash"       # one test
BAGUS_TEST_DB=PostgreSql BAGUS_TEST_CONNECTION="Host=localhost;Username=...;Password=...;Database={db}" dotnet run --project tests/BagusErp.Tests
python tests/e2e/e2e.py                                                     # browser test, needs a running demo
```

`{db}` is replaced by a new database name for each run. The live AI tests run when `BAGUS_AI_KEY` and `BAGUS_AI_MODEL` are set.
