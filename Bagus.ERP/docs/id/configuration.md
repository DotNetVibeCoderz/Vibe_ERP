# Konfigurasi

Pengaturan dibaca berurutan dari `appsettings.json`, `appsettings.{Environment}.json`, lalu variabel lingkungan. Pada variabel lingkungan, tulis `:` sebagai `__`, misalnya `Database__Provider`. Jangan menyimpan rahasia di berkas JSON.

| Pengaturan | Bawaan | Arti |
| --- | --- | --- |
| `Database:Provider` | `PostgreSql` | `PostgreSql`, `SqlServer`, `MySql` (juga untuk MariaDB), atau `Sqlite` |
| `Database:ServerVersion` | | Khusus MySQL atau MariaDB, misalnya `8.4.0-mysql` atau `11.4.0-mariadb`. Kosong berarti server ditanya saat mulai |
| `ConnectionStrings:Default` | | Wajib, kecuali untuk SQLite |
| `Database:AutoMigrate` | `true` | Membuat dan memperbarui tabel saat mulai |
| `Setup:CompanyName`, `Setup:AdminPassword` | | Dipakai sekali, saat basis data masih kosong |
| `Demo:Enabled` | `false` | Mengisi basis data kosong dengan data contoh |
| `Cache:Provider` | `None` | `None`, `Hybrid`, atau `Fusion` |
| `Cache:Redis` | | Alamat Redis atau Valkey, misalnya `localhost:6379` |
| `Storage:Provider` | `File` | `File`, `S3`, atau `Azure` |
| `Storage:Path` | `App_Data/files` | Folder untuk `File` |
| `DataProtection:Path` | `App_Data/keys` | Kunci cookie masuk dan rahasia verifikasi dua langkah. Semua node harus memakai folder yang sama; sertakan dalam cadangan |
| `App:BaseUrl` | | Alamat publik, untuk tautan di email |
| `Security:RequireMfa` | `false` | Semua orang wajib memasang verifikasi dua langkah |
| `Oidc:*`, `Email:*`, `Antivirus:*` | | Lihat di bawah |
| `Workers:Enabled` | `true` | Menjalankan pekerjaan latar di dalam web |
| `Plugins:Path`, `Plugins:Trusted` | `plugins` | Lihat [Plugin](plugins.md) |
| `Plugins:AllowUpload` | `false` | Terima plugin lewat API. Lihat [Plugin](plugins.md#memasang-tanpa-akses-ke-server) |
| `Workflows:AllowPrivateNetwork` | `false` | Izinkan alur kerja memanggil http dan alamat di jaringan sendiri. Untuk pengujian; lihat [Alur kerja](workflows.md#koneksi) |
| `Modules:Disabled` | `[]` | Modul opsional yang tidak dipakai, misalnya `["iot"]` |
| `RateLimit:ApiPerMinute` | `1200` | Per pengguna |
| `RateLimit:LoginPerMinute` | `15` | Per alamat |
| `Ai:Endpoint`, `Ai:ApiKey`, `Ai:Model`, `Ai:Models` | | Lihat di bawah |
| `Iot:Mqtt:Host`, `Port`, `Tls`, `User`, `Password` | port `1883` | Broker MQTT |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | | Mengirim trace dan metrik ke kolektor OpenTelemetry |

## Basis data

PostgreSQL adalah pilihan yang disarankan. SQL Server, MySQL 8.0+, dan MariaDB 10.11+ didukung dan diuji dengan rangkaian tes yang sama. SQLite hanya untuk demo dan pengembangan: hanya satu penulis pada satu waktu, dan program menolak berjalan dengannya di mode produksi kecuali mode demo aktif.

Setiap penyedia punya migrasi sendiri yang dijalankan saat mulai. EF Core memakai kunci, jadi beberapa node boleh mulai bersamaan. Untuk menjalankannya sendiri, atur `Database:AutoMigrate` ke `false` lalu buat skripnya:

```bash
dotnet tool restore
dotnet ef migrations script --idempotent --project src/Providers/BagusErp.Data.PostgreSql -o upgrade.sql
```

### MySQL dan MariaDB

Keduanya memakai `Database:Provider=MySql` dan migrasi yang sama, melalui penyedia EF Core 10 berlisensi MIT [Microting.EntityFrameworkCore.MySql](https://github.com/microting/Pomelo.EntityFrameworkCore.MySql) (lanjutan Pomelo). Gunakan InnoDB, yang merupakan bawaan. Tabel dibuat dengan `utf8mb4`.

```bash
export Database__Provider=MySql
export ConnectionStrings__Default="Server=db;Database=bagus;User ID=bagus;Password=..."
export Database__ServerVersion=11.4.0-mariadb   # opsional; menghemat satu panggilan saat mulai
```

Pengguna basis data perlu hak membuat dan mengubah tabel di basis data tersebut. Bagus ERP memulai setiap transaksi dalam `READ COMMITTED`, sama seperti di PostgreSQL dan SQL Server, dan mengunci baris stok dengan `SELECT ... FOR UPDATE`, sehingga dua posting tidak bisa sama-sama mengambil stok terakhir. Cadangkan dengan `mysqldump --single-transaction` atau `mariadb-dump --single-transaction`.

Waktu disimpan dalam UTC dan ditampilkan dalam zona waktu perusahaan, yaitu `Asia/Jakarta` kecuali Anda mengubahnya di **Administrasi > Perusahaan**. "Hari ini" pada dokumen baru dan laporan adalah tanggal di zona tersebut.

## Cache

Cache bersifat opsional. Semuanya tetap bekerja tanpanya.

| `Cache:Provider` | `Cache:Redis` | Cocok untuk |
| --- | --- | --- |
| `None` | | Instalasi kecil, mencari masalah |
| `Hybrid` | kosong | Satu node, hanya paket Microsoft |
| `Fusion` | kosong | Satu node. Menyajikan nilai terakhir saat basis data lambat atau mati |
| `Hybrid` | diisi | Beberapa node yang menerima nilai berumur beberapa menit di node lain |
| `Fusion` | diisi | Beberapa node. Backplane Redis langsung membersihkan memori node lain |

Yang disimpan di cache: dasbor, aturan pajak, tabel pajak, dan definisi kolom tambahan. Perubahan pada data sumbernya langsung membersihkan entri terkait. Kunci cache memuat tenant, dan kunci dasbor juga memuat perusahaan, cabang, dan peran, sehingga tidak ada yang menerima angka milik pengguna lain. Stok, saldo, jurnal, dan pemeriksaan izin tidak pernah diambil dari cache ini.

Bila Redis mati, halaman tetap berjalan dari basis data.

## Penyimpanan berkas

```bash
# S3 atau server yang kompatibel
Storage__Provider=S3
Storage__S3__Bucket=bagus
Storage__S3__Region=ap-southeast-3
Storage__S3__ServiceUrl=https://minio.example.com   # hanya untuk server yang kompatibel
Storage__S3__AccessKey=...                          # kosongkan untuk memakai peran mesin
Storage__S3__SecretKey=...

# Google Cloud Storage
Storage__Provider=Gcs
Storage__Gcs__Bucket=bagus
Storage__Gcs__CredentialsFile=/secrets/service-account.json   # kosongkan untuk memakai service account mesin

# Azure Blob
Storage__Provider=Azure
Storage__Azure__ConnectionString=...
Storage__Azure__Container=bagus
```

Sudah diuji terhadap Azure Blob Storage, server Ceph, dan Versity S3 Gateway. AWS S3 sendiri belum dicoba. Untuk server yang kompatibel, `ServiceUrl` adalah alamat tanpa nama bucket.

## Single sign-on

Semua penyedia OpenID Connect bisa dipakai, misalnya Entra ID, Google Workspace, atau Keycloak. Daftarkan alamat `https://erp.example.com/signin-oidc` di sana.

```bash
Oidc__Authority=https://login.microsoftonline.com/{tenant}/v2.0
Oidc__ClientId=...
Oidc__ClientSecret=...
Oidc__Name="Akun perusahaan"    # teks pada tombol
Oidc__AutoCreateRole=           # kode peran untuk orang yang belum dikenal; kosong berarti ditolak
Oidc__TrustEmail=false          # true hanya bila penyedia memeriksa alamat tetapi tidak mengirim email_verified
```

Saat pertama kali masuk, akun dihubungkan ke pengguna dengan alamat email terverifikasi yang sama. Peran tetap diatur di Bagus ERP. Verifikasi dua langkah Bagus ERP tidak ditanyakan setelah single sign-on, jadi wajibkan di penyedianya.

## Email

```bash
Email__Host=smtp.example.com
Email__Port=587
Email__Security=StartTls        # StartTls, SslOnConnect, atau None
Email__UserName=...
Email__Password=...
Email__From=erp@example.com
Email__AllowedDomains__0=example.com   # opsional: laporan terjadwal hanya dikirim ke domain ini
App__BaseUrl=https://erp.example.com
```

Tanpa `Email:Host` tidak ada yang dikirim. Notifikasi dikirim ke orang yang membiarkan email aktif di pengaturannya. Isi `Email:AllowedDomains` di produksi supaya jadwal laporan tidak bisa mengirim angka ke luar perusahaan.

## Antivirus

Isi `Antivirus:Host` dan `Antivirus:Port` (3310) dengan alamat daemon ClamAV untuk memeriksa setiap lampiran sebelum disimpan. Bila pemindai tidak menjawab, unggahan ditolak.

## AI

Layanan apa pun dengan endpoint chat yang kompatibel dengan OpenAI bisa dipakai, termasuk Ollama lokal:

```bash
Ai__Endpoint=http://localhost:11434/v1/
Ai__Model=qwen3
```

Kosongkan `Ai:Endpoint` untuk OpenAI. Modelnya harus mendukung pemanggilan tool. Tanpa model, asisten tidak aktif; prakiraan permintaan dan transaksi tidak wajar tetap berjalan tanpa model apa pun.

### Beberapa model

`Ai:Models` berisi daftar model yang bisa dipilih pengguna di asisten. Model pertama menjadi bawaan dan juga melayani fitur AI lain (tanya dokumen, baca faktur, langkah AI di alur kerja). `Ai:Model` tetap berlaku dan menjadi entri pertama.

```json
"Ai": {
  "Models": [
    { "Key": "gpt", "Name": "GPT-5 mini", "Endpoint": "https://NAME.openai.azure.com/openai/v1/", "ApiKey": "...", "Model": "gpt-5-mini" },
    { "Key": "claude", "Name": "Claude Sonnet 5.5", "Provider": "Anthropic", "ApiKey": "...", "Model": "claude-sonnet-5-5",
      "Headers": { "anthropic-workspace-id": "..." } },
    { "Key": "local", "Name": "Qwen3 (lokal)", "Endpoint": "http://localhost:11434/v1/", "Model": "qwen3", "Vision": false }
  ]
}
```

| Isian | Arti |
| --- | --- |
| `Key` | Disimpan di setiap percakapan; bawaannya `Model` |
| `Name` | Tampil di pilihan model; bawaannya `Model` |
| `Provider` | `OpenAI` (bawaan) untuk endpoint apa pun yang kompatibel dengan OpenAI: OpenAI, Azure OpenAI (`/openai/v1/`), Ollama, DeepSeek, Gemini, OpenRouter, Hugging Face. `Anthropic` untuk Claude |
| `Endpoint`, `ApiKey`, `Model` | Seperti di atas; setiap entri perlu kunci atau endpoint |
| `Vision` | `true` (bawaan) bila model bisa membaca gambar. Gambar ditolak untuk model lain |
| `MaxOutputTokens` | Batas panjang jawaban; Anthropic memakai 8192 bila kosong |
| `Headers` | Header tambahan, misalnya `anthropic-workspace-id` |

Sebagai variabel lingkungan: `Ai__Models__0__Model=gpt-5-mini`, `Ai__Models__1__Provider=Anthropic`, dan seterusnya.

### Berkas di percakapan

Pengguna bisa melampirkan sampai 10 berkas, masing-masing 20 MB, pada satu pertanyaan: gambar (PNG, JPEG, GIF, WebP) dan dokumen (PDF, Word, Excel, PowerPoint, teks, Markdown, CSV, JSON, XML, HTML, RTF, EPUB, YAML). Dokumen diubah menjadi Markdown dengan [MarkItDotNet](https://github.com/elbruno/ElBruno.MarkItDotNet) sekali saja, saat diterima, lalu disimpan bersama percakapan. Dokumen pendek dikirim utuh ke model. Dari dokumen yang panjang hanya potongan yang paling cocok dengan pertanyaan yang dikirim (BM25 atas potongan sekitar 1.200 karakter, total 16.000 karakter, ditambah bagian awal setiap berkas), jadi kontrak yang panjang hanya memakan beberapa ribu token per pertanyaan, bukan seluruhnya. Empat gambar terakhir dalam percakapan ikut dikirim pada setiap pertanyaan, sehingga pertanyaan lanjutan tentang gambar tetap bisa dijawab. Berkas disimpan seperti lampiran, diperiksa antivirus bila sudah diatur, dan dihapus saat percakapan dibersihkan atau dihapus.

Pertanyaan dan angka yang diperlukan untuk menjawabnya dikirim ke layanan yang Anda atur. Alamat email, nomor ponsel, NIK, dan NPWP disamarkan lebih dulu. Nama pelanggan dan karyawan tidak disamarkan. Pakai model lokal bila data itu tidak boleh keluar dari jaringan Anda.

## IoT

Isi `Iot:Mqtt:Host` untuk berlangganan `bagus/telemetry/{kode perangkat}`; pesan JSON-nya memuat kunci perangkat di `key`. Perangkat juga bisa mengirim lewat HTTP ke `/api/v1/iot/telemetry/{kode}` dengan header `X-Device-Key`. Buat perangkat, kunci, dan batas alarmnya di **Internet of things > Perangkat IoT**. Nilai di luar batas akan membuka tiket.

## Bahasa lain

`Localization__Cultures__0=ar-SA` menambah bahasa. Teksnya berasal dari modul atau plugin dengan `i18n/ar.json`; teks yang belum ada tampil dalam bahasa Inggris. Bahasa kanan-ke-kiri mendapat tata letak cermin. Tanggal tetap memakai kalender Masehi.

## Passkey

Passkey terikat pada alamat yang dipakai orang. Di belakang proxy yang mengubah host, isi `Passkeys__Domain` dengan nama host publik (misalnya `erp.example.com`).

## Riwayat sensor

Bacaan dirangkum per jam dan perangkat, lalu bacaan mentah yang lebih tua dari `Iot__KeepRawDays` (30) dihapus. Isi 0 untuk menyimpan semuanya.

## Pengingat dan tautan pembayaran

- `finance.reminder-days` (parameter): hari setelah jatuh tempo saat pelanggan diingatkan lewat email, misalnya `3, 14, 30`. Setiap faktur mendapat setiap tingkat sekali. Perlu email; pelanggan bisa dikecualikan dengan **Kirim pengingat pembayaran**.
- `finance.transfer-instructions` (parameter): teks di halaman pembayaran, misalnya bank dan nomor rekening.
- `Payments:Secret` (setelan, minimal 16 karakter): menandatangani konfirmasi ke `POST /api/v1/pay/callback/signed`. Header `X-Signature` berisi HMAC-SHA256 heksadesimal dari isi `{"token": "...", "amount": 100000, "reference": "..."}`. Plugin bisa menambah penyedia sendiri dengan `IPaymentGateway`.

### Layanan pembayaran Indonesia

Lima layanan sudah tersedia. Masing-masing muncul setelah kuncinya diisi; pada permintaan pembayaran, **Layanan pembayaran** diisi dengan kodenya. Semuanya memakai sandbox kecuali `Production` bernilai `true`, hanya menerima Rupiah, dan halaman layanan menampilkan semua metodenya (virtual account, QRIS, dompet digital, kartu, gerai ritel). Arahkan notifikasi (webhook) layanan ke `{App:BaseUrl}/api/v1/pay/callback/{kode}`; untuk Duitku dan iPaymu alamat ini dikirim bersama setiap tautan.

| Layanan | Kode | Setelan | Cara konfirmasi diperiksa |
| --- | --- | --- | --- |
| Midtrans (Snap) | `midtrans` | `Payments__Midtrans__ServerKey`, `SignatureKey` (sejak Oktober 2026 kunci tersendiri; bawaannya sama dengan server key), `PreviousSignatureKey` saat rotasi | Tanda tangan SHA-512 notifikasi |
| Xendit (Invoices) | `xendit` | `Payments__Xendit__SecretKey`, `CallbackToken` (verification token di pengaturan webhook) | Token di `x-callback-token` |
| DOKU (Checkout) | `doku` | `Payments__Doku__ClientId`, `SecretKey` | Tanda tangan HMAC-SHA256 header dan isi |
| Duitku (POP) | `duitku` | `Payments__Duitku__MerchantCode`, `ApiKey` | Tanda tangan HMAC-SHA256 versi 2 |
| iPaymu | `ipaymu` | `Payments__Ipaymu__Va`, `ApiKey` | Transaksi ditanyakan kembali ke iPaymu |

`Payments__{Layanan}__Production=true` beralih ke layanan sungguhan, dan `ExpiryDays` (7) mengatur masa berlaku tautan. Konfirmasi yang sah tetapi bukan pembayaran (pending, kedaluwarsa, gagal) dijawab dan tidak dibukukan; pembayaran dibukukan sekali, berapa kali pun dikirim ulang. Pakai akun kliring layanan sebagai **Dibayar ke** bila layanan mencairkan dana belakangan, supaya penerimaan dan pencairan bisa dicocokkan.

Kelimanya diuji terhadap tiruan yang menjawab seperti tiap layanan, mengikuti dokumentasinya per Desember 2026. Belum dijalankan terhadap sandbox; coba satu pembayaran per layanan di sandbox-nya sebelum dipakai sungguhan.
- `App:BaseUrl` (setelan) adalah awal tautan pembayaran.
