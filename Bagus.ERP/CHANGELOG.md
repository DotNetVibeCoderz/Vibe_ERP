# Changelog

The format follows [Keep a Changelog](https://keepachangelog.com), versions follow [Semantic Versioning](https://semver.org).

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
