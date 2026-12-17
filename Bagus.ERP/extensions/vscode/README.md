# Bagus ERP for Visual Studio Code

Develop for [Bagus ERP](https://github.com/DotNetVibeCoderz/Vibe_ERP/tree/main/Bagus.ERP) without leaving the editor.

- **Sites.** Connect to one or more installations with an API client or a user name. Secrets stay in the editor's secret storage. The status bar shows the site in use and warns about failed events and workflows.
- **Data browser.** Record types by module, records with paging and search. A record opens as JSON; saving sends it with its version, so a change somebody else made in the meantime is refused, not overwritten. **Copy as SDK code** writes working code in C#, TypeScript, Python, Go or Java.
- **Extensions.** Functions (run them with JSON input), workflows, reports, dashboards, pages, web parts, page zones, custom record types and custom fields of the site.
- **Workflow designer.** The canvas of the web app, for `.workflow.json` files (**Open in workflow designer**) and for workflows of the site. Send files to the site or save the site's workflows as files.
- **Events and plugins.** Recent events, failed ones can be delivered again. Installed plugins, roll back, remove, restart.
- **Projects.** New project and new item from the templates of the `bagus` CLI, build, test and deploy as tasks, a local ERP with sample data, and **Debug plugin**: it starts the local ERP with your plugin and attaches the .NET debugger.
- **Help while writing.** Snippets (`erptype`, `erpfield`, `erpfunction`, `erphandler`, `erprule`, `erpevent`), record type keys and event names as suggestions, JSON schemas for `bagus.json` and workflow files, and warnings for rules a compiler cannot see: a tax rate in code, `Guid.NewGuid()` for ids, `double` for money.

Needs the CLI for project commands: `dotnet tool install -g BagusErp.Cli`. Debugging needs the C# extension.

Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.

## Bahasa Indonesia

Ekstensi ini menyambungkan VS Code ke situs Bagus ERP: peramban data, fungsi, perancang alur kerja, event, plugin, proyek baru, build, uji, debug, dan pemasangan. Teks ekstensi tersedia dalam bahasa Indonesia bila VS Code memakai bahasa Indonesia. Rahasia situs disimpan di penyimpanan rahasia editor, bukan di pengaturan.
