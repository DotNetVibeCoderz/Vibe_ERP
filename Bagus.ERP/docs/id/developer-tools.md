# Alat pengembang

Alat untuk membangun di atas Bagus ERP: templat proyek, baris perintah `bagus`, paket pengujian, Bagus App Generator, serta ekstensi VS Code dan Visual Studio. Semuanya memanggil API publik dengan hak akun yang dipakai untuk masuk; tidak ada yang bisa melebihi hak akun itu.

## Templat

```bash
dotnet new install BagusErp.Templates
bagus new                           # daftar templat
bagus new plugin Fleet              # plugin dengan tipe data, fungsi, halaman, dan tes
bagus new web Shop --language Python
bagus new type Vehicle              # di dalam plugin: tipe data; juga function, handler, webpart, page, workflow
```

| Templat | Bahasa | Isinya |
| --- | --- | --- |
| `plugin` | C# | Tipe data, aturan, halaman, web part, fungsi, dan alur kerja di dalam ERP |
| `web` | C#, TypeScript, Python, Go, Java | Aplikasi web yang memakai ERP lewat SDK |
| `job` | C#, TypeScript, Python, Go, Java | Job terjadwal, misalnya impor malam hari |
| `worker`, `webhook`, `integration` | C# | Layanan latar belakang, penerima webhook, layanan yang menyelaraskan sistem lain |
| `host` | C# | Host ERP sendiri dengan modul pilihan |

Setiap proyek punya `bagus.json` berisi perintah build, uji, jalankan, dan pasang. Alat-alat membacanya.

## Baris perintah

```bash
dotnet tool install -g BagusErp.Cli
bagus dev                           # ERP lokal dengan data contoh dan plugin di folder ini, di http://localhost:5080
bagus dev --launch-profile          # atau: profil peluncuran untuk F5 di Visual Studio, lihat di bawah
bagus plugin deploy --restart       # build plugin lalu kirim ke server
bagus workflow design approvals/purchase.workflow.json
bagus status                        # versi, modul, dan kesehatan server
bagus events --status deadletter    # event yang gagal; --retry {id} mengirim ulang
bagus check -s erp-jakarta          # perintah server dari Bagus Toolbox: check, backup, restore, move, logs, fix; lihat toolbox.md
```

Server dan akun diambil dari `--url`, `BAGUS_URL`, `BAGUS_CLIENT_ID`, dan `BAGUS_CLIENT_SECRET` (atau `--user` dengan `BAGUS_PASSWORD`). Perintah lain ada di [API dan SDK](api-and-sdks.md).

ERP lokal diunduh sekali dari rilis GitHub dengan versi yang sama. Atur `BAGUS_HOST` ke folder publish `BagusErp.Web` untuk memakai build sendiri.

## Paket pengujian

`BagusErp.Testing` menjalankan ERP lengkap di memori bersama plugin Anda, di SQLite, untuk setiap kelas tes:

```csharp
public sealed class Fixture : IAsyncLifetime
{
    public ErpTestHost Erp { get; private set; } = null!;
    public async ValueTask InitializeAsync() => Erp = await ErpTestHost.StartAsync([new FleetModule()]);
    public ValueTask DisposeAsync() => Erp.DisposeAsync();
}
```

`CreateAsync`, `GetAsync`, `ActAsync`, `CallAsync`, dan `DeliverEventsAsync` mencakup sebagian besar tes; `AsAsync` menjalankan kode sebagai pengguna lain dengan izin pilihan.

## Debug plugin

- **Visual Studio:** jalankan `bagus dev --launch-profile`, atau **Extensions > Bagus ERP > Siapkan debug F5 untuk plugin**. Pilih profil *Bagus ERP (local)* lalu tekan F5. ERP lokal berjalan dengan plugin yang dimuat langsung dari hasil build (`Plugins:Dev`), jadi breakpoint tercapai dan cukup dengan build.
- **VS Code:** **Bagus ERP: Debug plugin** menjalankan ERP lokal lalu menyambungkan debugger .NET. Memerlukan ekstensi C#.

`Plugins:Dev` hanya dibaca di lingkungan Development.

## Galeri Pengembangan Kustom

Contoh yang berjalan beserta kodenya: aplikasi web dan job dalam lima bahasa, penerima webhook, bagian plugin (tipe data, fungsi, handler dokumen, web part, halaman), plugin Loyalty, dan enam alur kerja siap pakai. Setiap contoh berasal dari templat, proyek contoh, atau alur kerja siap pakai yang di-build dan diuji di setiap versi, sehingga galeri tidak bisa menampilkan kode yang sudah tidak berjalan. Contoh bisa disalin, diunduh sebagai zip, dan dicoba di situs.

- **Web:** `dotnet run --project tools/BagusErp.Gallery.Web`. Uji coba memanggil situs dari server galeri, jadi hanya alamat di `Gallery:TrySites` yang diizinkan (di Development juga `http://localhost:5080`); `Gallery:AnySite` = `true` mengizinkan alamat apa pun, untuk galeri di komputer sendiri.
- **Desktop** (Windows, macOS, Linux): `dotnet run --project tools/BagusErp.Gallery.Desktop`. Uji coba bisa ke alamat apa pun yang Anda isi.

## Bagus App Generator

Editor kode desktop dengan asisten *Jack - The Code Bender*. Jack membuat dan mengubah proyek dari templat, melakukan build dan uji, membaca tipe data dan fungsi ERP yang tersambung, dan mencari di web bila diminta. Perintah yang ingin dijalankannya ditampilkan dulu. Model: Azure OpenAI, OpenAI, Claude, Gemini, Ollama, dan DeepSeek; pengaturan ada di `app.config` dan bisa diubah di aplikasi. **Rancang alur kerja** membuka berkas `.workflow.json` di kanvas.

## Ekstensi VS Code

Pasang *Bagus ERP* dari Marketplace, atau `code --install-extension bagus-erp-1.1.0.vsix`.

| Bagian | Fungsinya |
| --- | --- |
| Situs | Satu atau beberapa instalasi, masuk dengan klien API atau pengguna. Rahasia disimpan di penyimpanan rahasia editor. Bilah status memperingatkan event dan alur kerja yang gagal |
| Data | Tipe data per modul beserta datanya. Data dibuka sebagai JSON; menyimpan mengirimnya bersama versinya, sehingga perubahan orang lain di antaranya ditolak. **Salin sebagai kode SDK** untuk lima bahasa |
| Ekstensi | Fungsi (dijalankan dengan masukan JSON), alur kerja, laporan, dasbor, halaman, web part, zona halaman, tipe dan field kustom |
| Perancang alur kerja | Kanvas aplikasi web untuk berkas `.workflow.json` dan alur kerja situs; kirim berkas ke situs atau simpan alur kerja situs sebagai berkas |
| Event, plugin | Event terakhir dan pengiriman ulang yang gagal; plugin terpasang, kembalikan versi, hapus, mulai ulang |
| Proyek | Proyek dan item baru, build, uji, ERP lokal, debug, pemasangan |
| Menulis | Cuplikan (`erptype`, `erpfield`, `erpfunction`, `erphandler`, `erprule`, `erpevent`), saran tipe data dan nama event, skema untuk `bagus.json` dan berkas alur kerja, serta peringatan untuk tarif pajak di kode, `Guid.NewGuid()` untuk id, dan `double` untuk uang |

## Ekstensi Visual Studio

Untuk Visual Studio 2026. Berjalan di luar proses Visual Studio. **View > Other Windows > Bagus ERP** menampilkan situs yang dipakai beserta ringkasan, data, fungsi, alur kerja, event, dan plugin. Di menu **Extensions > Bagus ERP**: buka berkas alur kerja di perancang (di peramban), kirim alur kerja atau data ke situs, siapkan debug F5, pasang plugin, dan buat proyek dari templat. Rahasia dienkripsi untuk pengguna Windows.
