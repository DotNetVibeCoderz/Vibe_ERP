# Contributing · Berkontribusi

1. Open an issue first for anything larger than a small fix. · Buka issue dulu untuk perubahan besar.
2. Run the tests ([how](docs/en/architecture.md#tests)). Changes to posting, stock or tax need a test that fails without them.
3. Keep both languages complete: the English text in code, the Indonesian in `i18n/id.json`, and both `docs/en` and `docs/id`. A test finds missing translations.
4. After changing an entity, add a migration for **all three** providers:
   ```bash
   dotnet tool restore
   for p in Sqlite PostgreSql SqlServer MySql; do dotnet ef migrations add Name --project src/Providers/BagusErp.Data.$p; done
   ```
5. Never copy code from ERPNext, Odoo, iDempiere or any other GPL or LGPL project. New packages need a permissive licence (MIT, Apache-2.0, BSD).
6. Update `Progress.md` and `CHANGELOG.md`.

Contributions are licensed under Apache-2.0.
