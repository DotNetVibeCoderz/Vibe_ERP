# BagusPlugin

| Part | File |
|---|---|
| Record type, rule, event handler | `BagusPlugin/Vehicle.cs` |
| Function | `BagusPlugin/PickVehicle.cs` |
| Web part for dashboards | `BagusPlugin/CapacityPart.razor` |
| Page | `BagusPlugin/FleetPage.razor` |
| Workflow | `workflows/new-vehicle.workflow.json` |
| Indonesian texts | `BagusPlugin/i18n/id.json` |

Install the command line once with `dotnet tool install -g BagusErp.Cli`.

```bash
dotnet run --project BagusPlugin.Tests    # tests, with a throwaway database
bagus dev                                 # a local ERP with sample data and this plugin, http://localhost:5080
bagus workflow push workflows/new-vehicle.workflow.json
bagus plugin deploy                       # sends it to the server in BAGUS_URL
```

`bagus plugin deploy` needs `Plugins:AllowUpload=true` on the server and the permission `platform.plugins.update`. Outside development the server also wants the SHA-256 of the plugin in `Plugins:Trusted`; the answer tells you the value. You can also copy `dotnet publish BagusPlugin -c Release -o <erp>/plugins/BagusPlugin` by hand. The plugin is loaded at the next start; its tables are created then.
