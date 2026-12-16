# bagus

Command line tool for Bagus ERP.

```bash
dotnet tool install -g BagusErp.Cli
export BAGUS_URL=https://erp.example.com BAGUS_CLIENT_ID=... BAGUS_CLIENT_SECRET=...
bagus list sales-orders --filter status=Approved
bagus export items --format csv -o items.csv
bagus import items items.csv --dry-run
bagus dashboard executive -o executive.pdf
bagus --help
```

Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.
