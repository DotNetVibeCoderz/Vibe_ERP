<p align="center"><img src="assets/icon.png" width="96" alt="Bagus ERP"></p>

# Bagus ERP

ERP modular sumber terbuka untuk .NET 10 dan Blazor, lengkap dengan akuntansi dan pajak Indonesia. Cakupannya: keuangan, penjualan, pembelian, persediaan, produksi, SDM dan penggajian, serta CRM dan proyek.

[English](README.md) · **Bahasa Indonesia**

![Dasbor eksekutif](docs/images/dashboard-id.png)

> Versi 1.2 melanjutkan rencana yang sudah tuntas, tetapi belum punya pengguna produksi. Sebelum merencanakan pemakaian produksi, baca [Progress.md](Progress.md) untuk mengetahui apa yang sudah diuji dan apa yang belum ada. Nilai pajak masih nilai awal dan perlu diperiksa konsultan pajak.

## Instalasi

Satu skrip per platform memasang rilis terbaru sebagai layanan, beserta runtime .NET yang dibutuhkan, dan mencocokkan unduhan dengan checksum yang disimpan GitHub untuk rilis itu. Jalankan skrip yang sama lagi untuk memperbarui; setelan dan data tetap ada. Setiap skrip punya `--help`.

| Platform | Perintah |
| --- | --- |
| Linux (Ubuntu, Debian, Fedora, RHEL, openSUSE) | `curl -fsSL https://raw.githubusercontent.com/DotNetVibeCoderz/Vibe_ERP/main/Bagus.ERP/deploy/install/install-linux.sh \| sudo bash -s -- --with-postgres --domain erp.contoh.co.id` |
| macOS | `curl -fsSL https://raw.githubusercontent.com/DotNetVibeCoderz/Vibe_ERP/main/Bagus.ERP/deploy/install/install-macos.sh \| sudo bash -s -- --demo` |
| Windows (PowerShell sebagai administrator) | `irm https://raw.githubusercontent.com/DotNetVibeCoderz/Vibe_ERP/main/Bagus.ERP/deploy/install/install-windows.ps1 -OutFile install-windows.ps1; .\install-windows.ps1 -Demo` |
| Docker Compose (sistem apa pun yang ada Docker) | `curl -fsSL https://raw.githubusercontent.com/DotNetVibeCoderz/Vibe_ERP/main/Bagus.ERP/deploy/install/install-docker.sh \| bash -s -- --domain erp.contoh.co.id` |
| Kubernetes (Helm) | `curl -fsSL https://raw.githubusercontent.com/DotNetVibeCoderz/Vibe_ERP/main/Bagus.ERP/deploy/install/install-kubernetes.sh \| bash -s -- --registry ghcr.io/org-saya --domain erp.contoh.co.id --connection "Host=...;Database=bagus;..."` |

- `--demo` (`-Demo`) memakai SQLite dengan data contoh, untuk mencoba. Untuk pemakaian sungguhan pilih `--with-postgres` (Linux, macOS) atau basis data yang sudah ada dengan `--database PostgreSql|SqlServer|MySql --connection "..."`.
- Di Linux, `--domain` memasang Caddy dengan HTTPS dari Let's Encrypt; nama itu harus mengarah ke server. Tanpa itu aplikasi hanya mendengarkan di `127.0.0.1`, karena login dari luar server butuh HTTPS.
- Start pertama menampilkan kata sandi `admin`. Rinciannya: [deployment](docs/id/deployment.md#skrip-instalasi).

### Bagus Toolbox

Aplikasi desktop untuk merawat server Bagus ERP, di komputer ini atau lewat SSH: pemeriksaan kesehatan dengan skor, cadangan dan pemulihan (terenkripsi, diperiksa), pindah ke server baru sekali jalan, log yang dikelompokkan per masalah, temuan keamanan dengan perbaikan yang lebih dulu menunjukkan apa yang akan dilakukan, analisis oleh model AI pilihan Anda, serta laporan PDF dan Word. Perintah yang sama ada di CLI `bagus`.

| Sistem | Installer di [rilis terbaru](https://github.com/DotNetVibeCoderz/Vibe_ERP/releases/latest) |
| --- | --- |
| Windows | `bagus-toolbox-<versi>-win-x64-setup.exe` (tanpa hak administrator), atau zip portabel |
| Ubuntu, Debian | `sudo apt install ./bagus-toolbox_<versi>_amd64.deb` (juga `arm64`) |
| Linux lain | `bagus-toolbox-<versi>-linux-x64.tar.gz`, lalu `./install.sh` |
| macOS | `bagus-toolbox-<versi>-osx-arm64.dmg` (Apple silicon) atau `osx-x64` (Intel) |

![Bagus Toolbox](docs/images/toolbox-overview-id.png)

Rinciannya: [Bagus Toolbox](docs/id/toolbox.md).

## Coba dari kode sumber

Anda hanya perlu .NET 10 SDK. Demo memakai SQLite, jadi tidak ada lagi yang harus dipasang.

```bash
dotnet run --project src/Host/BagusErp.Web --launch-profile demo
```

Buka <http://localhost:5080>, lalu masuk dengan salah satu pengguna berikut. Kata sandinya `Demo12345!`.

| Pengguna | Peran | Yang bisa dicoba |
| --- | --- | --- |
| `admin` | Administrator | Semuanya |
| `direktur` | Direktur | Dasbor eksekutif, persetujuan bernilai besar |
| `finance` | Manajer keuangan | Persetujuan, tutup periode |
| `akuntan` | Akuntan | Faktur, pembayaran, jurnal |
| `salesmgr`, `sales` | Penjualan | Penawaran, pesanan, pipeline |
| `purchasing` | Pembelian | Permintaan, pesanan, perbandingan vendor |
| `gudang` | Gudang | Penerimaan, pengiriman, gudang 3D |
| `produksi` | Produksi | Perintah kerja, MRP |
| `hrd` | Manajer SDM | Kehadiran, cuti, penggajian |
| `kasir` | Kasir | Kasir (POS) |
| `auditor` | Auditor | Membaca semuanya, tidak mengubah apa pun |

Perusahaan demonya menjual furnitur kantor dan memiliki transaksi saling terkait selama dua belas bulan.

## Kemampuan utama

- **Satu alur dokumen di semua modul.** Draf, Diajukan, Disetujui, Diposting, Dibatalkan. Posting menulis jurnal dan mutasi stok dalam satu transaksi basis data. Koreksi dilakukan dengan jurnal balik; data keuangan tidak pernah dihapus.
- **Siap untuk Indonesia.** PPN dengan DPP 11/12, PPh 21 (TER dan Pasal 17), PPh 23 dan 4(2), BPJS, bukti potong, PPnBM, XML e-Faktur. Setiap tarif punya tanggal berlaku, jadi transaksi lama tetap memakai aturan lamanya.
- **Asisten yang membaca berkas Anda.** Riwayat chat tersimpan, beberapa model AI (yang kompatibel OpenAI dan Claude), gambar dan dokumen dalam pertanyaan, jawaban dengan tabel, kode, dan media.
- **Bayar daring.** Tautan pembayaran lewat Midtrans, Xendit, DOKU, Duitku, atau iPaymu; setiap konfirmasi diperiksa sebelum dibukukan tepat sekali.
- **Toko dengan koneksi buruk.** Kasir yang tetap menjual saat luring dan membukukan setiap penjualan tepat sekali begitu tersambung lagi.
- **Impor dan ekspor.** Semua data master bisa diekspor ke dan diimpor dari Excel maupun CSV. Dasbor bisa diekspor ke PDF dan Excel.
- **Bisa disesuaikan tanpa kode.** Kolom tambahan, jenis catatan buatan sendiri beserta rumusnya, aturan persetujuan, perancang laporan, perancang dasbor, terjemahan, tema.
- **Bisa disesuaikan dengan kode.** [Plugin](docs/id/plugins.md) menambah catatan, aturan, layar, dan endpoint tanpa menyentuh inti.
- **Terbuka.** REST, gRPC, SignalR, webhook bertanda tangan, feed OData untuk alat BI, CLI, dan klien untuk [.NET, JavaScript/TypeScript, Python, Go, Java, dan Rust](docs/id/api-and-sdks.md).
- **Fitur opsional.** Asisten AI, tanya dokumen, faktur pemasok dibaca menjadi draf, prakiraan permintaan, pemeriksaan transaksi tidak wajar, telemetri IoT lewat MQTT, gudang 3D dengan VR, dan aplikasi desktop.
- **Cara masuk pilihan.** Kata sandi dengan faktor kedua, passkey, atau single sign-on.
- **Infrastruktur bebas dipilih.** PostgreSQL, SQL Server, MySQL, MariaDB, atau SQLite (khusus demo). Cache opsional dengan HybridCache atau FusionCache, dengan atau tanpa Redis. Berkas di disk, S3, Azure Blob, atau Google Cloud Storage.

| | |
| --- | --- |
| ![Dokumen](docs/images/document-id.png) Jejak status, diskusi, berkas, dan riwayat di setiap dokumen | ![Gudang](docs/images/warehouse-id.png) Gudang 3D yang terhubung ke stok |
| ![Asisten](docs/images/assistant-id.png) Asisten hanya melihat data yang boleh dilihat peran Anda | ![Mode gelap](docs/images/dark-document.png) Mode gelap |
| ![Kasir](docs/images/pos-id.png) Kasir (POS) | ![Pipeline](docs/images/pipeline-id.png) Pipeline penjualan |

<p align="center"><img src="docs/images/mobile-dashboard.png" width="220" alt="Dasbor di ponsel"> <img src="docs/images/mobile-document.png" width="220" alt="Dokumen di ponsel"> <img src="docs/images/mobile-pos.png" width="220" alt="Kasir di ponsel"></p>

## Dokumentasi

| Untuk pengguna | Untuk administrator | Untuk pengembang |
| --- | --- | --- |
| [Mulai cepat](docs/id/getting-started.md) | [Administrasi](docs/id/administration.md), [alur kerja](docs/id/workflows.md) | [Arsitektur](docs/id/architecture.md) |
| [Panduan pengguna](docs/id/user-guide.md) | [Konfigurasi](docs/id/configuration.md) | [API dan SDK](docs/id/api-and-sdks.md), [alat pengembang](docs/id/developer-tools.md) |
| [Akuntansi dan pajak](docs/id/accounting-and-tax.md), [perbandingan dengan Odoo dan ERPNext](docs/id/comparison.md) | [Deployment](docs/id/deployment.md), [Bagus Toolbox](docs/id/toolbox.md) | [Plugin](docs/id/plugins.md) |

[Peta jalan](PLAN.md) · [Perkembangan](Progress.md) · [Catatan perubahan](CHANGELOG.md) · [Berkontribusi](CONTRIBUTING.md) · [Keamanan](SECURITY.md)

## Mulai proyek sendiri

```bash
dotnet new install BagusErp.Templates
dotnet new bagus-host -n ErpSaya          # ERP tanpa layar, dengan REST API
dotnet new bagus-plugin -n Armada         # plugin
dotnet new bagus-integration -n SinkronMalam
dotnet new bagus-webhook -n Penerima
dotnet tool install -g BagusErp.Cli       # perintah bagus
```

Paketnya ada di [nuget.org](https://www.nuget.org/packages?q=BagusErp).

## Performa terukur

Satu laptop menjalankan web, server PostgreSQL, dan pembangkit beban sekaligus. Delapan pengguna masing-masing menjalankan 25 alur lengkap: pesanan, pengiriman, faktur, jurnal.

| Langkah | p50 | p95 |
| --- | --- | --- |
| Posting faktur | 52 ms | 97 ms |
| Posting pengiriman | 61 ms | 227 ms |
| Daftar 50 pesanan | 3 ms | 4 ms |
| Neraca | 7 ms | 24 ms |
| Dasbor eksekutif, tanpa cache / FusionCache | 39 ms / 1,4 ms | 53 ms / 11 ms |

Sekitar 60 dokumen terposting per detik dengan memori 290 MB. Setiap dokumen berisi satu baris.

Laptop yang sama dengan **300 orang simulasi**, masing-masing bertindak setiap 2 sampai 12 detik. Dokumennya berisi 50 baris dari 200 barang yang sama, jadi semuanya berebut stok yang sama. Diukur tiga menit setelah satu menit awal, 85 panggilan per detik, tanpa galat:

| Langkah | p50 | p95 | Target p95 |
| --- | --- | --- | --- |
| Membuat pesanan | 25 ms | 57 ms | |
| Posting pengiriman | 58 ms | 164 ms | 500 ms |
| Posting faktur | 51 ms | 88 ms | 500 ms |
| Membaca pesanan | 4 ms | 10 ms | 200 ms |
| Daftar 50 pesanan | 2 ms | 6 ms | 200 ms |
| Neraca | 15 ms | 29 ms | |

Pengujian ini lewat REST, tidak termasuk 300 layar peramban yang terbuka. Ulangi dengan `dotnet run -c Release --project tests/BagusErp.Perf -- http://127.0.0.1:5080 office 300 240`, atau `8 25` untuk tabel pertama. Naikkan `RateLimit:ApiPerMinute` lebih dulu.

## Lisensi dan kredit

Apache-2.0. Lihat [LICENSE](LICENSE) dan [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Desainnya mengambil gagasan dari ERPNext, Odoo, dan iDempiere; tidak ada kode mereka yang dipakai.

**Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.**
