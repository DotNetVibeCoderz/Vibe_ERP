# BagusErp.Plugin.Loyalty

Sample plugin: customers earn points when their invoices are posted. It shows an entity defined by attributes, an event handler, an endpoint, a UI slot and translations.

```bash
dotnet publish samples/BagusErp.Plugin.Loyalty -c Release -o plugins/BagusErp.Plugin.Loyalty
```

Start the host with `Plugins:Path` set to that `plugins` folder. Outside development, also add the file's SHA-256 to `Plugins:Trusted`.

Contoh plugin: pelanggan mendapat poin saat fakturnya diposting. Di luar lingkungan pengembangan, tambahkan SHA-256 berkasnya ke `Plugins:Trusted`.

Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.
