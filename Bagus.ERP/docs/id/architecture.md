# Arsitektur

Bagus ERP adalah modular monolith: satu proses dan satu basis data, dibagi menjadi modul dengan batas yang dijaga oleh tes.

```mermaid
flowchart TB
  subgraph Kanal
    UI[Layar Blazor] --- REST --- gRPC --- CLI[CLI dan SDK]
  end
  Kanal --> Kernel
  subgraph Modul
    Finance --- Sales --- Purchasing --- Inventory --- Manufacturing --- Hr --- Crm
  end
  Kernel[Kernel: dokumen, metadata, izin, audit, outbox, laporan] --> Modul
  Modul -- "hanya lewat Contracts" --> Modul
  Kernel --> DB[(PostgreSQL / SQL Server / SQLite)]
  Kernel --> Outbox[[Outbox]]
  Outbox --> Worker[Worker: handler, webhook]
  Outbox --> Live[Pembaruan langsung]
  Ext[Ekstensi: AI, IoT, 3D] --> Kernel
```

| Folder | Isi |
| --- | --- |
| `src/Kernel` | `Abstractions` (yang dilihat modul dan plugin) dan `Kernel` (cara kerjanya) |
| `src/Modules/{Nama}` | Modulnya, dan `Contracts` untuk modul lain |
| `src/Localization` | Pajak dan penggajian Indonesia |
| `src/Extensions` | AI, IoT, 3D. Tidak ada yang bergantung padanya |
| `src/Providers` | Basis data, cache, penyimpanan berkas |
| `src/Host` | `Web`, `Worker`, serta `Hosting` dan `Composition` bersama (daftar modul, data contoh) |
| `sdk`, `tools`, `templates`, `samples` | Klien, CLI, templat `dotnet new`, contoh plugin |
| `tests` | Tes, tes peramban, alat ukur performa |

## Bagaimana dokumen diposting

1. Layar, REST, atau gRPC memanggil `DocumentService`. Layanan ini memeriksa izin, perusahaan, status, dan versi.
2. Satu transaksi basis data dimulai. Handler dokumen menjalankan aturannya dan memanggil modul lain lewat kontrak: `ILedger` menulis jurnal, layanan persediaan menulis mutasi stok dengan penguncian.
3. Entri audit dan event di outbox ditulis dalam transaksi yang sama. Bila ada yang gagal, tidak ada yang tersimpan.
4. Setelah commit, worker mengambil event dari outbox, menjalankan handler, dan memanggil webhook. Setiap node web juga mengikuti outbox untuk menyegarkan layar.

## Metadata

`[ErpType]` dan `[Field]` menjelaskan satu jenis catatan sekali saja. Dari situ terbentuk tabel, daftar, formulir, endpoint REST, OpenAPI, izin, impor, ekspor, dan sumber laporan. Jurnal, stok, dan pajak adalah kode biasa yang teruji, bukan metadata.

## Keputusan

Inilah alasan bila hasilnya berbeda dari [solution-design.md](https://github.com/DotNetVibeCoderz/Vibe_ERP/blob/main/Bagus.ERP/solution-design.md).

| Keputusan | Alasan |
| --- | --- |
| Dua proyek per modul, bukan lima | Batas yang penting ada di antara modul, dan itu diuji. Lapisan di dalam modul cukup berupa folder |
| Satu `DbContext` untuk semua modul | Posting melintasi modul dan harus satu transaksi |
| Layanan aplikasi dan outbox kecil, bukan Mediator dan Wolverine | Semua kanal sudah memakai layanan yang sama. Outbox-nya cukup sekitar 100 baris tanpa broker |
| Blazor Interactive Server, bukan Auto | Satu cara memuat data dan satu tempat untuk izin. Konsekuensinya: satu koneksi per pengguna, tidak bisa luring |
| Kueri EF Core untuk laporan, bukan Dapper | Filter tenant dan perusahaan berlaku otomatis. Waktu laporan jauh di bawah target |
| Cookie, bearer token, dan client credentials, bukan OpenIddict | Cukup untuk satu instalasi. Pengguna bisa masuk lewat penyedia OIDC luar; Bagus ERP sendiri bukan penyedia |
| Saldo stok dikunci sekaligus, dengan urutan tetap, di awal posting | Dengan satu kunci per baris, 300 orang yang berbagi 200 barang menunggu sampai 30 detik. Lihat [Progress.md](https://github.com/DotNetVibeCoderz/Vibe_ERP/blob/main/Bagus.ERP/Progress.md) |
| Layanan tambahan memakai protokol umum (SMTP, ClamAV INSTREAM, OIDC) | Tidak ada SDK vendor di kernel; tes memakai tiruan kecil, CI memakai program aslinya |
| MigraDoc dan PDFsharp **6.2** | Lisensi MIT. Versi sesudahnya beralih ke AGPL, jadi jangan diperbarui |
| Id dari `SequentialId` | UUIDv7 yang selalu naik dalam satu proses. Lapisan FIFO dan cursor bergantung pada urutannya |
| SQL Server menyimpan id sebagai `binary(16)` | `uniqueidentifier` diurutkan dari byte terakhir, sehingga urutan waktunya hilang |
| Split query | Tanpa itu, dokumen beserta barisnya menggandakan hasil |
| API menolak kolom tak dikenal dan kolom sistem | Salah ketik atau upaya mengisi `companyId` dilaporkan, bukan diabaikan |
| Setiap node web membaca outbox untuk pembaruan langsung | Berlaku untuk berapa pun node dan worker terpisah, tanpa Redis |
| Cache opsional yang membungkus `HybridCache` | FusionCache, HybridCache, dan Redis cukup diatur, tanpa mengubah kode |
| Alur kerja menyimpan keadaannya setelah setiap panggilan ke luar | Bila langkah berikutnya gagal, email atau permintaan web tidak terulang. Konsekuensinya satu penulisan tambahan per panggilan |
| Alur kerja berjalan dengan hak terkini orang yang menerbitkannya, atau orang yang memulainya secara manual | Alur kerja tidak pernah bisa melebihi hak seseorang, dan pencabutan hak langsung berlaku |
| Satu kanvas alur kerja, JavaScript biasa tanpa framework | Aplikasi web, CLI, Bagus App Generator, dan VS Code menampilkan berkas yang sama |
| Alur kerja hanya boleh memanggil koneksi terdaftar dengan alamat https publik | Tanpa itu, siapa pun yang merancang alur kerja bisa menjangkau jaringan dalam |
| Galeri menampilkan berkas dari templat dan proyek contoh, bukan salinannya sendiri | Yang ditampilkan di-build dan diuji di setiap versi |
| Ekstensi Visual Studio berjalan di luar proses dan membuka kanvas di peramban | Remote UI tidak bisa memuat web view. Masalah di ekstensi tidak dapat menghentikan Visual Studio |
| Templat cetak memakai Scriban dan tampil dalam bingkai tanpa skrip | Lisensi BSD, tanpa akses ke objek .NET, perulangan dan keluaran dibatasi. Nilai dikodekan sebelum dilihat templat |
| PDF dokumen memakai tata letak standar; templat sendiri dicetak lewat browser | Mengubah HTML bebas menjadi PDF di server butuh mesin browser atau pustaka dengan lisensi yang tidak cocok |
| Kasir luring berupa halaman statis, bukan Blazor | Interactive Server butuh koneksi. Kasir menulis penjualan ke perangkat dulu; kunci penjualan membuat pengiriman ganda tidak berbahaya |
| Revaluasi saldo valas dibalik keesokan harinya | Pembayaran sesudahnya menampilkan seluruh selisih terealisasi, dan faktur tidak perlu kurs kedua |
| Komisi dan revaluasi membuat barisnya sendiri, dan sekali lagi saat diposting | Isi draf harus masih benar pada saat itu; bila tidak, pengguna diminta menyimpan ulang |
| Bagian tangguhan dan angsuran pinjaman diposting bersama dokumennya, bertanggal akhir bulan masing-masing | Tidak ada yang harus dijalankan tiap bulan, dan membatalkan dokumen menarik semua bagian |
| Dokumen berulang menyalin kolom yang bisa diketik pengguna, dan berjalan dengan hak terkini pembuat jadwal | Salinan tidak pernah melebihi yang bisa dibuat orang itu secara manual; bila gagal, jadwal berhenti, bukan melewatkan satu bulan |
| Faktur bercicilan punya satu tagihan terbuka per cicilan | Laporan umur dan pengingat melihat setiap jatuh tempo; kredit melunasi cicilan terakhir lebih dulu |
| Konfirmasi pembayaran ditandatangani dengan rahasia bersama; penyedia datang sebagai plugin | Tanpa akun tidak ada penyedia yang bisa diuji; tanda tangan menjaga endpoint publik |
| Reservasi stok dinyalakan per perusahaan | Menyalakannya di semua tempat akan menolak pengiriman yang sebelumnya berhasil |
| Varian adalah barang biasa yang menyebut barang aslinya | Semua laporan, daftar harga, dan dokumen bekerja dengan varian tanpa perubahan |
| Layar barcode, kasir, dan halaman tanda tangan adalah halaman biasa | Bisa dipakai di ponsel tanpa koneksi langsung Blazor, dan halaman tanda tangan tanpa masuk |
| Tanda tangan menyimpan hash dokumen seperti yang dilihat penanda tangan | Membuktikan apa yang ditandatangani tanpa menyimpan salinan; dokumen yang berubah tidak bisa ditandatangani dengan tautan lama |
| Portal adalah layanan di lapisan komposisi | Portal membaca beberapa modul untuk satu mitra; modul tidak perlu tahu, dan kuerinya tidak pernah keluar dari mitra itu |
| Halaman survei dan berhenti berlangganan publik dengan token | Orang luar menjawab tanpa akun; tautan berhenti berlangganan ditandatangani sehingga tak ada yang bisa mengeluarkan orang lain dari daftar |
| MySQL dan MariaDB lewat penyedia Microting; tanpa Oracle | Microting.EntityFrameworkCore.MySql (MIT), lanjutan Pomelo, mendukung EF Core 10 dan kedua server. Penyedia buatan Oracle berlisensi GPL-2.0 (MySQL) atau ketentuan Oracle sendiri; Bagus ERP hanya memakai lisensi permisif |
| Titik pesan ulang tetap rumus | Di reorder lab (`tools/BagusErp.ReorderLab`) Q-learning tabular 43-72% lebih mahal daripada titik pesan ulang dengan stok pengaman di keempat pola permintaan, dengan tingkat layanan lebih rendah |
| Riwayat sensor dirangkum per jam di basis data yang sama | Tabel tetap kecil dan berjalan di semua penyedia; TimescaleDB butuh waktu di primary key tabel bacaan |
| Tanya dokumen mencari potongan menurut katanya (BM25) | Tidak perlu layanan embedding dan semua basis data bisa; model hanya menjawab dari potongan yang ditemukan, yang boleh dibaca pengguna |
| Passkey lewat Fido2NetLib | Verifikasi WebAuthn mudah keliru; pustaka yang terawat (MIT) mengerjakannya. Opsi dikirim tersegel bersama jawaban, jadi tidak ada state yang disimpan |
| Tanpa Rust di server | Tidak ada hasil ukur yang membutuhkannya; sebagian besar waktu ada di EF Core dan basis data. Rust didukung sebagai klien (`sdk/rust`) |

## Tes

```bash
dotnet run --project tests/BagusErp.Tests                                   # semua, di SQLite
dotnet run --project tests/BagusErp.Tests -- -class "*FlowTests"            # satu kelas
dotnet run --project tests/BagusErp.Tests -- -method "*Order_to_cash"       # satu tes
BAGUS_TEST_DB=PostgreSql BAGUS_TEST_CONNECTION="Host=localhost;Username=...;Password=...;Database={db}" dotnet run --project tests/BagusErp.Tests
python tests/e2e/e2e.py                                                     # tes peramban, perlu demo yang berjalan
```

`{db}` diganti dengan nama basis data baru setiap kali dijalankan. Tes AI langsung berjalan bila `BAGUS_AI_KEY` dan `BAGUS_AI_MODEL` diisi.
