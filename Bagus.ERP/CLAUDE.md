# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

Bagus ERP is a modular monolith ERP on .NET 10 with Blazor. `Bagus.ERP.txt` is the brief and `solution-design.md` the original design (both Indonesian). Where the code differs from the design, `docs/en/architecture.md` (Decisions) says why. `Progress.md` lists what is tested, unproven and missing: keep it current as work lands.

## Commands

```bash
dotnet build Bagus.ERP.slnx
dotnet run --project src/Host/BagusErp.Web --launch-profile demo   # http://localhost:5080, SQLite + sample data, admin / Demo12345!
dotnet run --project tests/BagusErp.Tests                          # all tests (xUnit v3 executable), about 1 minute on SQLite
dotnet run --project tests/BagusErp.Tests -- -class "*FlowTests"
dotnet run --project tests/BagusErp.Tests -- -method "*Order_to_cash"
python tests/e2e/e2e.py                                            # browser test against a running demo
dotnet run --project tests/BagusAppGen.Tests                       # also tests/BagusErp.Gallery.Desktop.Tests; headless windows
dotnet run --project tests/BagusErp.VisualStudio.Tests             # Windows only, not in the solution
cd extensions/vscode && npm ci && npm test                         # real VS Code against a running demo
dotnet pack Bagus.ERP.slnx -c Release -o artifacts
```

- Other databases: set `BAGUS_TEST_DB` (`PostgreSql`, `SqlServer`, `MySql` for MySQL or MariaDB; `BAGUS_TEST_SERVER_VERSION` optional) and `BAGUS_TEST_CONNECTION` containing `{db}`. Live AI tests need `BAGUS_AI_KEY`, `BAGUS_AI_MODEL` and optionally `BAGUS_AI_ENDPOINT`.
- Migrations: `dotnet tool restore`, then `dotnet ef migrations add <Name> --project src/Providers/BagusErp.Data.<Provider>` for **all three** providers.
- Demo data lives in `src/Host/BagusErp.Web/App_Data`; delete the folder to seed again. Stop the running host before building, or the DLLs are locked.
- SDK tests (`sdk/js`, `sdk/python`, `sdk/go`, `sdk/java`) need `BAGUS_URL` pointing to a demo host; see each README.
- `global.json` pins a .NET 10 SDK on purpose; the machine may also have .NET 11.

## Architecture

- **Metadata first.** `[ErpType]` and `[Field]` on an entity produce its table, REST endpoints, permissions (`{module}.{key}.{action}`), list, form, import, export and report source. A new record type usually needs no UI or endpoint code.
- **All channels share services.** UI, REST, gRPC and AI tools call `EntityService`, `DocumentService`, `ReportEngine` and so on. Permission checks and validation belong there, never in an endpoint or page.
- **Documents.** `DocumentService` is the state machine. Posting runs a `DocumentHandler<T>` in one transaction together with the journal (`ILedger`), stock, audit entry and outbox event. Nested `InTransactionAsync` uses savepoints.
- **Modules** reference only the kernel and other modules' `*.Contracts` projects. `ArchitectureTests` enforces it. There is a single `ErpDbContext`.
- **Workflows** (`Kernel/Extending`). `WorkflowEngine` walks a graph and saves its state after every outside call. The canvas in `BagusErp.Web/wwwroot/workflow` is shared: DevKit embeds it and the VS Code build copies it, so it must not depend on Blazor or the web app. After changing its texts, list them in `designer-texts.json` (a test checks).
- **Developer tools** (`tools`, `extensions`, `templates`) reach the ERP only through the public API. `BagusErp.DevKit` is shared by the CLI, Bagus App Generator, the gallery and the Visual Studio extension.
- **Events.** `OutboxDispatcher` (worker) runs handlers and webhooks; `LiveTail` (every web node) feeds live screens. Handlers may run twice.
- **Blazor** runs as Interactive Server. Pages use `Ui.Try(sp => ...)`, which opens one DI scope per operation; do not inject scoped services or the DbContext into components.

## Rules that are easy to break

- Posted financial data is never edited or deleted, only reversed. Stock may not go negative.
- Tax rates and BPJS values are dated data. Add a dated row; never put a rate in code.
- Money is `decimal`. New ids come from `SequentialId.Next()`, not `Guid.NewGuid()` or `CreateVersion7()`: FIFO and cursors rely on their order.
- `RecordBinder` refuses unknown and system fields on purpose (a test guards this).
- Cached data must go through `ErpCache`, with the entity types it depends on.
- UI text is English in code, with Indonesian in `src/Kernel/BagusErp.Kernel/i18n/id.json` or the module's own file. A test fails on missing translations. Documentation exists twice: `docs/en` and `docs/id`.
- PDFsharp/MigraDoc must stay on 6.2.x: later versions are AGPL. Only permissive licences; never copy code from ERPNext, Odoo or iDempiere.
- Keep the credit "Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil" in the app and docs.
- Keys for NuGet publishing and LLM tests are outside the repository; `Bagus.ERP.txt` lists the paths. Never copy them in. Publishing packages needs the user's explicit approval.
