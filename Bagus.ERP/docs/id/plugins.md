# Plugin

Sebelum menulis plugin, periksa dulu apakah kolom tambahan, jenis catatan buatan sendiri, aturan persetujuan, atau webhook sudah cukup. Semua itu tidak perlu kode dan tetap aman saat versi diperbarui.

## Membuat plugin

```bash
dotnet new bagus-plugin -n Armada
cd Armada
dotnet publish -c Release -o /path/ke/erp/plugins/Armada
```

Jalankan ulang host. Nama folder dan DLL harus sama. Host membuat tabel plugin serta menambahkan menu, formulir, API, dan izinnya. Contoh lengkap ada di [samples/BagusErp.Plugin.Loyalty](https://github.com/DotNetVibeCoderz/Vibe_ERP/tree/main/Bagus.ERP/samples/BagusErp.Plugin.Loyalty).

## Jenis catatan

```csharp
[ErpType("armada-vehicles", "Vehicles", Icon = "LocalShipping")]
public sealed class Vehicle : MasterEntity
{
    [Field("Plate number", List = true, Required = true)] public string PlateNumber { get; set; } = "";
    [Field("Capacity (kg)", List = true)] public decimal CapacityKg { get; set; }
    [Field("Driver", Ref = "employees")] public Guid? DriverId { get; set; }
}
```

Dari atribut ini terbentuk tabel, daftar, formulir, endpoint REST, izin (`armada.armada-vehicles.read` dan seterusnya), impor, ekspor, dan sumber laporan. Turunkan dari `Document` untuk sesuatu yang punya nomor, status, dan persetujuan.

## Titik perluasan

| Untuk | Gunakan |
| --- | --- |
| Memeriksa catatan sebelum disimpan | `AddRecordRule<Vehicle, VehicleRule>()` |
| Bertindak saat dokumen diposting atau dibatalkan, dalam transaksi yang sama | `AddDocumentHandler<Rental, RentalHandler>()` |
| Bereaksi sesudahnya | `IEventHandler`; bisa berjalan dua kali, jadi buat idempoten |
| Membukukan jurnal | `ILedger` dari `BagusErp.Finance.Contracts` |
| Menggerakkan stok | Layanan di `BagusErp.Inventory.Contracts` |
| Membuat dokumen berikutnya | `AddConversion<From, To>(...)` |
| Menambah endpoint | `MapEndpoints`; panggil `ctx.Require("izin")` lebih dulu |
| Menambah menu atau panel di halaman catatan | `ContributeUi`, slot `record.side` |
| Menambah halaman | Komponen Razor dengan `@page` di dalam plugin |
| Menambah widget yang dapat dipasang pengguna di dasbornya | `ui.AddWebPart(new("fleet-count", "Vehicles", typeof(VehicleCount)))` |
| Menyediakan logika bisnis untuk alur kerja, API, asisten, dan plugin lain | `AddFunction<RouteDistance>()`, kelas turunan `ErpFunction<TInput, TOutput>` |
| Menambah dasbor atau laporan | `IDashboardProvider`, `IReportProvider` |
| Menerjemahkan | Embedded resource `i18n/id.json` dengan teks Inggris sebagai kunci |

## Aturan

- Pakai modul lain hanya lewat paket `Contracts`-nya.
- Jangan pernah menulis jurnal atau stok secara langsung; gunakan kontraknya supaya saldo tetap benar.
- Nilai uang memakai `decimal`. Jangan `double`.
- Tabel baru dibuat otomatis, tetapi **tabel yang sudah ada tidak diubah**. Bila versi berikutnya menambah kolom, sertakan skrip SQL-nya.

## Memasang tanpa akses ke server

Dengan `Plugins:AllowUpload` = `true`, administrator yang memiliki `platform.plugins.update` dapat mengirim plugin lewat `bagus plugin deploy`, ekstensi editor, atau `POST /api/v1/plugins/{name}`. Plugin disiapkan dulu lalu aktif pada start berikutnya; versi sebelumnya disimpan untuk `bagus plugin rollback`. Di luar lingkungan pengembangan, plugin juga harus terdaftar di `Plugins:Trusted`. Biarkan pengaturan ini mati bila tidak diperlukan: siapa pun yang boleh mengunggah plugin dapat menjalankan kode apa pun di server.

## Kepercayaan

Plugin berjalan dengan seluruh hak host. Di luar lingkungan pengembangan, host hanya mau berjalan bila SHA-256 setiap DLL plugin terdaftar:

```json
"Plugins": { "Trusted": [ "9f2c..." ] }
```

Pesan galat saat mulai menampilkan hash-nya. Periksa pluginnya sebelum Anda daftarkan. Daftar ini melindungi dari berkas yang ditukar, bukan dari plugin yang memang berbahaya.

## Memperbarui plugin

Versi baru boleh menambah tipe catatan dan field: tabel dan kolom yang belum ada dibuat saat mulai, dengan nilai kosong untuk baris yang sudah ada. Tidak ada yang dihapus atau diubah tipenya. Untuk hal lain, seperti mengisi field baru atau memindahkan data, daftarkan langkah:

```csharp
public sealed class FillTiers : IPluginMigration
{
    public string Id => "loyalty-0002-fill-tiers";   // berurutan, jangan diubah setelah dirilis
    public async Task UpAsync(PluginMigrationContext c, CancellationToken ct) { /* c.Db, c.Provider, c.Services */ }
}
services.AddPluginMigration<FillTiers>();
```

Langkah berjalan sekali, menurut urutan id, masing-masing dalam transaksi, setelah perusahaan pertama ada. Langkah yang gagal menghentikan start dan tidak menyimpan apa pun dari dirinya.

## Katalog

**Development > Katalog plugin** menampilkan plugin dari `Plugins:Catalog`, bawaannya `plugins.json` dari rilis terbaru, beserta keadaannya di sini. **Pasang** mengunduh zip, mencocokkan hash-nya dengan katalog, lalu menyiapkannya untuk start berikutnya. Aturannya sama dengan unggahan: `Plugins:AllowUpload` harus aktif, dan di luar development hash pustakanya harus ada di `Plugins:Trusted`; katalog menampilkan hash itu. Entri katalog berisi `name`, `version`, `description`, `author`, `license`, `url`, `zipSha256`, dan `dllSha256`.
