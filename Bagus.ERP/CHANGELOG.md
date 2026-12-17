# Changelog

The format follows [Keep a Changelog](https://keepachangelog.com), versions follow [Semantic Versioning](https://semver.org).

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
