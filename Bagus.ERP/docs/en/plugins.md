# Plugins

Before writing a plugin, check whether a custom field, a custom record type, an approval rule or a webhook is enough. Those need no code and survive every upgrade.

## Make one

```bash
dotnet new bagus-plugin -n Fleet
cd Fleet
dotnet publish -c Release -o /path/to/erp/plugins/Fleet
```

Restart the host. The folder and the DLL must have the same name. The host creates the plugin's tables and adds its menu, form, API and permissions. A complete example is [samples/BagusErp.Plugin.Loyalty](https://github.com/DotNetVibeCoderz/Vibe_ERP/tree/main/Bagus.ERP/samples/BagusErp.Plugin.Loyalty).

## A record type

```csharp
[ErpType("fleet-vehicles", "Vehicles", Icon = "LocalShipping")]
public sealed class Vehicle : MasterEntity
{
    [Field("Plate number", List = true, Required = true)] public string PlateNumber { get; set; } = "";
    [Field("Capacity (kg)", List = true)] public decimal CapacityKg { get; set; }
    [Field("Driver", Ref = "employees")] public Guid? DriverId { get; set; }
}
```

From these attributes follow the table, list, form, REST endpoints, permissions (`fleet.fleet-vehicles.read` and so on), import, export and report source. Derive from `Document` instead for something with a number, a status and approval.

## Extension points

| To | Use |
| --- | --- |
| Check a record before saving | `AddRecordRule<Vehicle, VehicleRule>()` |
| Act when a document is posted or cancelled, in the same transaction | `AddDocumentHandler<Rental, RentalHandler>()` |
| React afterwards | `IEventHandler`; it may run twice, so make it idempotent |
| Book a journal | `ILedger` from `BagusErp.Finance.Contracts` |
| Move stock | Services in `BagusErp.Inventory.Contracts` |
| Create the next document | `AddConversion<From, To>(...)` |
| Add an endpoint | `MapEndpoints`; call `ctx.Require("permission")` first |
| Add a menu or a panel on record pages | `ContributeUi`, slot `record.side` |
| Add a page | A Razor component with `@page` in the plugin |
| Add a widget that people put on their dashboards | `ui.AddWebPart(new("fleet-count", "Vehicles", typeof(VehicleCount)))` |
| Offer business logic to workflows, the API, the assistant and other plugins | `AddFunction<RouteDistance>()`, a class derived from `ErpFunction<TInput, TOutput>` |
| Add a dashboard or report | `IDashboardProvider`, `IReportProvider` |
| Translate | Embedded resource `i18n/id.json` with the English text as key |

## Rules

- Use other modules only through their `Contracts` packages.
- Never write journals or stock directly; use the contracts, so balances stay correct.
- Amounts are `decimal`. Never `double`.
- New tables are created automatically, but **existing tables are not altered**. When you add a field in a later version, ship an SQL script with it.

## Installing without access to the server

With `Plugins:AllowUpload` = `true`, an administrator with `platform.plugins.update` can send a plugin with `bagus plugin deploy`, the editor extensions or `POST /api/v1/plugins/{name}`. It is staged and becomes active at the next start; the previous version is kept for `bagus plugin rollback`. Outside development the plugin must also be listed in `Plugins:Trusted`. Leave the setting off when nobody needs it: who may upload a plugin can run any code on the server.

## Trust

A plugin runs with all the rights of the host. Outside development the host starts only when the SHA-256 of each plugin DLL is listed:

```json
"Plugins": { "Trusted": [ "9f2c..." ] }
```

The start-up error shows the hash. Review the plugin before you add it. The list protects against swapped files, not against a plugin that is itself harmful.

## Updating a plugin

A new version may add record types and fields: missing tables and columns are created at start, with an empty value for rows that exist. Nothing is dropped or changed in type. For anything else, such as filling a new field or moving data, register a step:

```csharp
public sealed class FillTiers : IPluginMigration
{
    public string Id => "loyalty-0002-fill-tiers";   // ordered, never changed once released
    public async Task UpAsync(PluginMigrationContext c, CancellationToken ct) { /* c.Db, c.Provider, c.Services */ }
}
services.AddPluginMigration<FillTiers>();
```

Steps run once, in the order of their ids, each in a transaction, after the first company exists. A failing step stops the start and keeps nothing of itself.

## Catalogue

**Development > Plugin catalogue** shows the plugins of `Plugins:Catalog`, by default the `plugins.json` of the latest release, with their state here. **Install** downloads the zip, checks its hash against the catalogue and stages it for the next start. The same rules as uploads apply: `Plugins:AllowUpload` must be on, and outside development the library's hash must be in `Plugins:Trusted`; the catalogue shows that hash. A catalogue entry has `name`, `version`, `description`, `author`, `license`, `url`, `zipSha256` and `dllSha256`.
