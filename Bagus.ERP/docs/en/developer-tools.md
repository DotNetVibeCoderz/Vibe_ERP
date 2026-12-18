# Developer tools

Tools for building on Bagus ERP: project templates, the `bagus` command line, a testing package, Bagus App Generator and extensions for VS Code and Visual Studio. They all call the public API with the rights of the account they sign in with; none of them can do more than that account.

## Templates

```bash
dotnet new install BagusErp.Templates
bagus new                           # lists the templates
bagus new plugin Fleet              # a plugin with a record type, a function, a page and tests
bagus new web Shop --language Python
bagus new type Vehicle              # inside a plugin: a record type; also function, handler, webpart, page, workflow
```

| Template | Languages | What it is |
| --- | --- | --- |
| `plugin` | C# | Record types, rules, pages, web parts, functions and workflows inside the ERP |
| `web` | C#, TypeScript, Python, Go, Java | A web app that uses the ERP through the SDK |
| `job` | C#, TypeScript, Python, Go, Java | A job for a schedule, for example a nightly import |
| `worker`, `webhook`, `integration` | C# | A background service, a webhook receiver, a service that keeps another system in step |
| `host` | C# | Your own ERP host with the modules you choose |

Every project has a `bagus.json` with its build, test, run and deploy commands. The tools read it.

## The command line

```bash
dotnet tool install -g BagusErp.Cli
bagus dev                           # a local ERP with sample data and the plugin of this folder, at http://localhost:5080
bagus dev --launch-profile          # instead: a launch profile for F5 in Visual Studio, see below
bagus plugin deploy --restart       # build the plugin and send it to the server
bagus workflow design approvals/purchase.workflow.json
bagus status                        # version, modules and health of the server
bagus events --status deadletter    # failed events; --retry {id} delivers one again
bagus check -s erp-jakarta          # the server commands of Bagus Toolbox: check, backup, restore, move, logs, fix; see toolbox.md
```

The server and the account come from `--url`, `BAGUS_URL`, `BAGUS_CLIENT_ID` and `BAGUS_CLIENT_SECRET` (or `--user` with `BAGUS_PASSWORD`). More commands in [API and SDKs](api-and-sdks.md).

The local ERP is downloaded once from the GitHub release of the same version. Set `BAGUS_HOST` to the publish folder of `BagusErp.Web` to use your own build.

## Testing package

`BagusErp.Testing` starts a complete ERP in memory with your plugin, on SQLite, for each test class:

```csharp
public sealed class Fixture : IAsyncLifetime
{
    public ErpTestHost Erp { get; private set; } = null!;
    public async ValueTask InitializeAsync() => Erp = await ErpTestHost.StartAsync([new FleetModule()]);
    public ValueTask DisposeAsync() => Erp.DisposeAsync();
}
```

`CreateAsync`, `GetAsync`, `ActAsync`, `CallAsync` and `DeliverEventsAsync` cover most tests; `AsAsync` runs code as another user with chosen permissions.

## Debugging a plugin

- **Visual Studio:** run `bagus dev --launch-profile`, or **Extensions > Bagus ERP > Set up F5 debugging of the plugin**. Choose the profile *Bagus ERP (local)* and press F5. The local ERP starts with the plugin loaded straight from its build output (`Plugins:Dev`), so breakpoints are hit and a build is all it needs.
- **VS Code:** **Bagus ERP: Debug plugin** starts the local ERP and attaches the .NET debugger. It needs the C# extension.

`Plugins:Dev` is read only in the Development environment.

## Custom Development Gallery

Working samples with their code: web apps and jobs in five languages, webhook receivers, plugin parts (record type, function, document handler, web part, page), the Loyalty plugin and the six ready-made workflows. Every sample comes from a template, a sample project or a ready-made workflow that is built and tested with each version, so the gallery cannot show code that no longer works. Samples can be copied, downloaded as a zip, and tried on a site.

- **Web:** `dotnet run --project tools/BagusErp.Gallery.Web`. Trying calls the site from the gallery's server, so only the addresses in `Gallery:TrySites` are allowed (in Development also `http://localhost:5080`); `Gallery:AnySite` = `true` allows any address, for a gallery on your own computer.
- **Desktop** (Windows, macOS, Linux): `dotnet run --project tools/BagusErp.Gallery.Desktop`. It tries samples on any address you enter.

## Bagus App Generator

A desktop code editor with the assistant *Jack - The Code Bender*. Jack creates and changes projects from the templates, builds and tests them, reads the record types and functions of a connected ERP, and searches the web when asked. Commands it wants to run are shown first. Models: Azure OpenAI, OpenAI, Claude, Gemini, Ollama and DeepSeek; settings are in `app.config` and can be changed in the app. **Design workflow** opens a `.workflow.json` file on the canvas.

## VS Code extension

Install *Bagus ERP* from the Marketplace, or `code --install-extension bagus-erp-1.2.0.vsix`.

| Part | What it does |
| --- | --- |
| Sites | One or more installations, signed in with an API client or a user. Secrets are kept in the editor's secret storage. The status bar warns about failed events and workflows |
| Data | Record types by module and their records. A record opens as JSON; saving sends it with its version, so a change made by someone else in the meantime is refused. **Copy as SDK code** for five languages |
| Extensions | Functions (run with JSON input), workflows, reports, dashboards, pages, web parts, page zones, custom types and fields |
| Workflow designer | The canvas of the web app for `.workflow.json` files and for workflows of the site; send files to the site or save the site's workflows as files |
| Events, plugins | Recent events and delivering failed ones again; installed plugins, roll back, remove, restart |
| Projects | New project and item, build, test, local ERP, debugging, deployment |
| Writing | Snippets (`erptype`, `erpfield`, `erpfunction`, `erphandler`, `erprule`, `erpevent`), suggestions for record types and event names, schemas for `bagus.json` and workflow files, and warnings for a tax rate in code, `Guid.NewGuid()` for ids and `double` for money |

## Visual Studio extension

For Visual Studio 2026. It runs outside the Visual Studio process. **View > Other Windows > Bagus ERP** shows the site in use with its overview, data, functions, workflows, events and plugins. In the **Extensions > Bagus ERP** menu: open a workflow file in the designer (in the browser), send a workflow or a record to the site, set up F5 debugging, deploy the plugin, and create a project from the templates. Secrets are encrypted for the Windows user.
