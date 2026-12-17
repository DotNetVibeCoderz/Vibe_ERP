# Deployment

| Ukuran | Bentuk |
| --- | --- |
| Kecil | Satu server: web dengan worker di dalamnya, PostgreSQL, reverse proxy |
| Menengah | Dua node web atau lebih, worker terpisah, basis data terpisah, Redis atau Valkey |
| Besar | Kubernetes dengan Helm chart dan basis data terkelola |

Yang sudah dicoba: hasil publish berjalan di mode produksi dengan PostgreSQL, worker terpisah mengirimkan event, CI membangun image Docker dan menjalankan berkas compose, dan Helm chart lolos `helm lint` serta bisa dirender. Unit systemd dan klaster sungguhan belum pernah dijalankan.

## Skrip instalasi

`deploy/install` berisi satu skrip per platform; skrip ini juga dilampirkan di setiap rilis. Semuanya memasang atau memperbarui sekaligus, mempertahankan setelan dan data saat pembaruan, dan menampilkan kata sandi `admin` pada start pertama.

| Skrip | Memasang | Lokasi |
| --- | --- | --- |
| `install-linux.sh` | Layanan systemd `bagus-erp`, runtime ASP.NET Core, opsional PostgreSQL (`--with-postgres`) dan Caddy dengan HTTPS (`--domain`) | `/opt/bagus-erp`, data `/var/lib/bagus-erp`, setelan `/etc/bagus-erp.env` |
| `install-macos.sh` | Layanan launchd `com.gravicode.bagus-erp` dengan akun Anda, opsional PostgreSQL dari Homebrew | `/usr/local/bagus-erp`, data dan `settings.env` di `/usr/local/var/bagus-erp` |
| `install-windows.ps1` | Windows service `BagusERP` sebagai Local Service, runtime ASP.NET Core | `C:\Program Files\BagusERP`, data dan `settings.json` di `C:\ProgramData\BagusERP` |
| `install-docker.sh` | Stack compose di atas, dibangun dari sumber rilis | `~/bagus-erp`, setelan di `~/bagus-erp/.env` |
| `install-kubernetes.sh` | Image dibangun dan didorong ke registry Anda, secret, dan chart Helm | Klaster Anda |

- Unduhan dicocokkan dengan SHA-256 yang dicatat GitHub untuk setiap berkas rilis. `--package` (`-Package`) memasang dari berkas yang Anda unduh, `--version` rilis tertentu, `--uninstall` menghapus layanan dan `--purge` juga datanya.
- Layanan mendengarkan di `127.0.0.1`. Login dari komputer lain butuh HTTPS: di Linux `--domain` memasang Caddy; di tempat lain pasang IIS, Caddy, atau Nginx di depannya.
- Skrip dijalankan di mesin Ubuntu, Windows, dan macOS yang bersih di CI, dan skrip Docker menjalankan stack compose di sana. Skrip Kubernetes belum dijalankan pada klaster.

## Docker Compose

```bash
cd deploy/docker
cp .env.example .env      # isi kata sandinya
docker compose up -d --build
```

Perintah ini menjalankan web, worker, PostgreSQL, Valkey, dan Caddy yang melayani HTTPS. Dengan `SITE_ADDRESS=localhost`, peramban akan memperingatkan soal sertifikat lokal. Gunakan nama domain publik yang mengarah ke server untuk mendapat sertifikat resmi.

## Layanan Linux

```bash
dotnet publish src/Host/BagusErp.Web -c Release -o /opt/bagus-erp
sudo cp deploy/systemd/bagus-erp.service /etc/systemd/system/
sudo systemctl enable --now bagus-erp
```

Pasang Nginx, Caddy, atau Apache di depannya untuk HTTPS. Proxy harus meneruskan WebSocket serta header `X-Forwarded-For` dan `X-Forwarded-Proto`.

## Windows dan IIS

Pasang .NET 10 Hosting Bundle, publish web-nya, lalu arahkan situs ke folder hasilnya. Aktifkan fitur WebSocket. Atur application pool ke *No Managed Code*, start mode *AlwaysRunning*, dan idle time-out `0` supaya pekerjaan latar terus berjalan. Beri akun pool akses tulis ke `App_Data`.

## Pengembangan dengan Aspire

`dotnet run --project src/Host/BagusErp.AppHost` menjalankan PostgreSQL dan Redis dalam container, host web, dan worker, dengan satu dasbor untuk log, trace, dan metrik. Perlu Docker atau Podman dan ditujukan untuk pengembangan; `Demo=false` mulai tanpa data contoh.

## Situs dokumentasi

`dotnet tool restore` lalu `dotnet docfx docs/docfx.json` membangun kedua bahasa dokumentasi ini ke `artifacts/docs-site`, lengkap dengan pencarian.

## Kubernetes

```bash
kubectl create secret generic bagus-erp \
  --from-literal=ConnectionStrings__Default="Host=...;Database=bagus;Username=...;Password=..." \
  --from-literal=Setup__AdminPassword="..."
helm install erp deploy/helm/bagus-erp --set image.web=... --set image.worker=... --set ingress.host=erp.example.com
```

Bangun dan unggah image-nya lebih dulu; belum ada image publik.

## Lebih dari satu node

- **Sticky session.** Layar menjaga koneksi langsung ke satu node. Load balancer harus mengirim satu peramban ke node yang sama.
- **Folder bersama.** `DataProtection:Path` harus folder yang sama di semua node. Begitu pula `Storage:Path` bila berkas disimpan di disk.
- **Worker.** Atur `Workers:Enabled=false` pada node web dan jalankan `BagusErp.Worker`. Menjalankan beberapa worker aman: setiap event hanya diambil satu worker.
- **Pembaruan langsung.** Setiap node web mengikuti tabel event sendiri, jadi backplane SignalR tidak diperlukan.
- **Cache.** Gunakan `Fusion` dengan Redis.

## Kesehatan dan pemantauan

| Alamat | Arti |
| --- | --- |
| `/health/live` | Proses menjawab |
| `/health/ready` | Basis data menjawab |

Log ditulis ke keluaran standar. Isi `OTEL_EXPORTER_OTLP_ENDPOINT` untuk trace dan metrik. Pantau jumlah event berstatus `DeadLetter` di tabel `outbox`.

## Cadangan dan pemulihan

Cadangkan tiga hal bersamaan: basis data, penyimpanan berkas, dan folder `DataProtection:Path` (tanpa folder ini semua orang harus masuk ulang dan memasang lagi verifikasi dua langkahnya). [Bagus Toolbox](toolbox.md) mengerjakan ketiganya dalam satu berkas yang diperiksa dan bisa dienkripsi (`bagus backup`), dan memindahkan seluruh instalasi ke server baru (`bagus move`).

```bash
pg_dump -Fc bagus > bagus-$(date +%F).dump
pg_restore --clean --if-exists -d bagus bagus-2026-12-16.dump
```

Cadangan baru bisa dipercaya setelah pernah dicoba dipulihkan. Setelah memulihkan, buka neraca saldo dan jalankan verifikasi jejak audit.

## Memperbarui versi

1. Baca [CHANGELOG.md](https://github.com/DotNetVibeCoderz/Vibe_ERP/blob/main/Bagus.ERP/CHANGELOG.md) dan buat cadangan.
2. Coba versi baru pada salinan basis data.
3. Ganti programnya lalu jalankan. Migrasi berjalan otomatis.

Migrasi hanya berjalan maju. Untuk kembali ke versi lama, pulihkan cadangan.

## Daftar periksa keamanan

- Hanya HTTPS, dan basis data tidak terjangkau dari luar.
- Kata sandi administrator pertama sudah diganti, mode demo mati.
- Rahasia disimpan di variabel lingkungan atau penyimpanan rahasia, bukan di berkas yang masuk kontrol versi.
- `Plugins:Trusted` hanya berisi plugin yang sudah Anda periksa.
- `Security:RequireMfa` aktif, atau single sign-on dengan langkah kedua di penyedianya.
- `Email:AllowedDomains` diisi bila laporan dikirim lewat email, dan `Antivirus:Host` diisi bila banyak orang mengunggah berkas.
- `DataProtection:Path` hanya bisa dibaca akun layanan: kuncinya tidak dienkripsi di disk.
