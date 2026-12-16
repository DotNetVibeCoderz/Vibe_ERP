# Desain Solusi ERP Open Source .NET + Blazor

Rancangan v0.1 · 16 Desember 2026 · Nama kerja: **Bagus ERP**

## 1. Visi: menggabungkan yang terbaik dari tiga ERP

Bagus ERP mengambil **konsep** terbaik ERPNext, Odoo, dan iDempiere, lalu membangunnya ulang dari nol di .NET. Kode sumber ketiganya tidak disalin, supaya lisensi GPL/LGPL tidak terbawa.

| Sumber | Yang diambil | Wujud di Bagus ERP | Yang dihindari |
| --- | --- | --- | --- |
| ERPNext | DocType: form, tabel, API, dan izin lahir dari metadata; fitur lengkap tanpa edisi berbayar | Entity Designer dan API otomatis; seluruh modul inti terbuka | Ketergantungan pada satu framework khusus dan satu jalur database |
| Odoo | Modul yang bisa dipasang, pewarisan view, tampilan modern, kanban, chatter, marketplace | Sistem plugin, view extension, UI berbasis workspace | Fitur penting terkunci di edisi berbayar; upgrade kustomisasi yang mahal |
| iDempiere | Application Dictionary, multi-organisasi, mesin dokumen dan posting, plugin OSGi, audit kuat | Hierarki tenant–perusahaan–cabang–gudang, state machine dokumen, multi-buku besar | Antarmuka lawas dan konfigurasi yang rumit |

## 2. Prinsip arsitektur

1. **Modular monolith lebih dulu.** Satu deployment, batas modul tegas. Modul baru dipecah menjadi layanan hanya bila beban atau tim memang menuntut.
2. **Core kecil, fitur sebagai modul.** AI, IoT, dan 3D bersifat opsional sehingga instalasi dasar tetap ringan.
3. **Metadata untuk yang generik, kode untuk yang kritis.** Master data boleh dibuat lewat designer; jurnal, stok, dan pajak ditulis sebagai kode yang diuji.
4. **API first.** UI dan integrasi memakai use case yang sama.
5. **Data keuangan tidak pernah dihapus.** Koreksi dilakukan dengan jurnal balik.

## 3. Arsitektur tingkat tinggi

```text
 Web (Blazor) · PWA/Mobile · Integrasi pihak ketiga · Perangkat IoT
        |              |                 |                  |
   [ Reverse proxy / API Gateway: YARP, TLS, rate limit ]  [ MQTT broker ]
        |                                                     |
 +------------------ ASP.NET Core Host ---------------------+ |
 | REST Minimal API | gRPC | SignalR/WebSocket | Blazor     | |
 | Pipeline: auth, tenant, validasi, audit, transaksi       | |
 | Modul: Finance, Sales, Purchase, Inventory, MFG, HR, CRM | |
 | Kernel: metadata, workflow, plugin, event, lokalisasi    | |
 +----------------------------------------------------------+ |
      |            |             |             |              |
  Database     Cache (Valkey)  Object      Message bus   Worker: job, 
  utama                        storage     (outbox)      laporan, AI, IoT
```

## 4. Pilihan teknologi

**.NET 10 (LTS)** menjadi dasar. .NET 11 sudah rilis, tetapi berstatus STS dan masa dukungannya berakhir pada bulan yang sama (November 2028), sedangkan .NET 10 memberi provider pihak ketiga waktu lebih matang.

| Kebutuhan | Pilihan | Catatan |
| --- | --- | --- |
| UI | Blazor Web App (Server + WebAssembly, render mode Auto) | Halaman berat data di Server; POS dan gudang di WASM/PWA |
| Komponen UI | MudBlazor | MIT |
| ORM | EF Core; Dapper untuk query laporan | Command lewat EF, query berat lewat SQL per provider |
| Identitas | ASP.NET Core Identity + OpenIddict | Bisa federasi ke Entra ID, Keycloak, Google |
| Mediator | Mediator (source generator) atau dispatcher sendiri | Menghindari lisensi komersial MediatR |
| Messaging | Wolverine, transport RabbitMQ / Azure Service Bus / SQS | MassTransit v9 berlisensi komersial |
| Mapping | Mapperly | Source generator, tanpa refleksi |
| Job | Quartz.NET | Terjadwal dan terdistribusi |
| Grafik | Apache ECharts (default), D3.js (khusus), Chart.js | Highcharts hanya adapter opsional karena berbayar untuk pemakaian komersial |
| Excel / PDF | ClosedXML; HTML ke PDF lewat Playwright | QuestPDF bisa jadi adapter bila syarat lisensinya terpenuhi |
| Observability | OpenTelemetry, Serilog, Grafana / Aspire Dashboard | Log, metrik, trace |
| Orkestrasi dev | .NET Aspire | Satu perintah untuk seluruh dependensi |

## 5. Struktur solusi

```text
src/
  Host/            BagusErp.Web, BagusErp.Worker, BagusErp.AppHost
  Kernel/          Abstractions, Metadata, Security, Tenancy,
                   Workflow, Plugins, Localization, Theming
  Modules/
    Finance/       Domain, Application, Infrastructure, Contracts, UI
    Sales/ Purchasing/ Inventory/ Manufacturing/ Hr/ Crm/ Project/
  Providers/
    Data.Sqlite  Data.PostgreSql  Data.SqlServer  Data.MySql  Data.Oracle
    Storage.FileSystem  Storage.S3  Storage.AzureBlob  Storage.Gcs
  Localization/    Indonesia (CoA, pajak, e-Faktur, payroll)
  Extensions/      AI, IoT, Visual3D
tests/             Unit, Integration (Testcontainers), Architecture, E2E
docs/  deploy/
```

Modul hanya boleh saling memakai lewat proyek `Contracts` dan event. Aturan ini diuji otomatis dengan architecture test.

## 6. Kernel, modul, dan ekstensibilitas

```csharp
public interface IErpModule
{
    ModuleManifest Manifest { get; }   // id, versi, dependensi
    void ConfigureServices(IServiceCollection s, IConfiguration c);
    void MapEndpoints(IEndpointRouteBuilder routes);
    void ContributeUi(IUiRegistry ui); // menu, widget, slot, halaman
}
```

Tingkat kustomisasi, dari yang paling aman:

1. **Konfigurasi**: parameter bertingkat (global, tenant, perusahaan, cabang, pengguna) dengan tanggal berlaku.
2. **Metadata**: custom field, form, list view, validasi, workflow, template cetak.
3. **Ekspresi dan skrip**: rumus dan aturan dalam sandbox terbatas, tanpa akses file atau jaringan.
4. **Webhook dan event**: integrasi tanpa mengubah core.
5. **Plugin .NET**: paket NuGet bertanda tangan, dimuat saat startup. `AssemblyLoadContext` mengisolasi dependensi, bukan keamanan, jadi plugin hanya dari sumber tepercaya.

UI menyediakan **extension slot** (tombol, tab, kolom) sehingga plugin tidak perlu menyalin halaman. Kustomisasi disimpan terpisah dari core agar upgrade tidak menimpanya.

## 7. Modul bisnis

| Modul | Cakupan utama |
| --- | --- |
| Finance | GL multi-buku, AP, AR, kas/bank, rekonsiliasi, aset tetap, anggaran, multi-mata uang, konsolidasi |
| Sales | Penawaran, order, pengiriman, faktur, harga dan diskon, komisi, POS |
| Purchasing | PR, RFQ, PO, penerimaan, three-way match, evaluasi vendor |
| Inventory / WMS | Multi-gudang, batch/serial, FIFO dan rata-rata, barcode, stock opname |
| Manufacturing | BOM, routing, MRP, work order, kapasitas, QC |
| HR & Payroll | Karyawan, absensi, cuti, gaji, PPh 21, BPJS |
| CRM & Project | Lead, pipeline, tiket, proyek, timesheet, penagihan |
| Platform | Workflow approval, notifikasi, dokumen, audit, impor/ekspor |

**Alur inti:** dokumen bergerak `Draft → Submitted → Approved → Posted → Cancelled (reversal)`. Saat `Posted`, posting engine membuat jurnal dan mutasi stok dalam satu transaksi database, lalu menulis event ke outbox.

## 8. Desain data

- **Multi-tenant** (Finbuckle atau buatan sendiri): kolom `TenantId` untuk instalasi kecil, schema atau database per tenant untuk isolasi lebih kuat.
- **Kunci** UUIDv7; nomor dokumen dibuat per perusahaan dan periode.
- **Angka uang** memakai `decimal` dengan presisi eksplisit dan aturan pembulatan per mata uang.
- **Konkurensi** optimistik dengan kolom versi; stok dan penomoran diberi penguncian khusus.
- **Custom field** disimpan sebagai JSON; field yang sering difilter dipromosikan menjadi kolom berindeks.

| Database | Penggunaan | Perhatian |
| --- | --- | --- |
| SQLite | Pengembangan dan demo saja | Ditolak saat startup di mode produksi |
| PostgreSQL | Rekomendasi produksi | pgvector untuk fitur AI |
| SQL Server | Enterprise Windows/Azure | Columnstore untuk laporan |
| MySQL / MariaDB | Didukung | Pastikan provider EF sudah mendukung versi EF yang dipakai |
| Oracle | Didukung | Batas nama objek dan perbedaan tipe boolean/JSON |

Setiap provider punya set migrasi sendiri, dan CI menjalankan integration test di semua database produksi.

## 9. API dan integrasi

| Kanal | Untuk | Ketentuan |
| --- | --- | --- |
| REST (Minimal API) | Integrasi umum, mobile | OpenAPI, versi `/api/v1`, paging cursor, header `Idempotency-Key` |
| gRPC | Antar layanan, volume tinggi, gateway IoT | Protobuf berversi, streaming |
| SignalR (WebSocket) | Notifikasi, dashboard live, kolaborasi | Grup per tenant; backplane saat lebih dari satu instance |
| Webhook | Memberi tahu sistem luar | Tanda tangan HMAC, retry, dead-letter |

Ketiga API memanggil handler yang sama, sehingga aturan izin dan validasi tidak berbeda antar kanal.

## 10. Penyimpanan file

```csharp
public interface IFileStorage
{
    Task<FileRef> SaveAsync(Stream data, FileMeta meta, CancellationToken ct);
    Task<Stream> OpenReadAsync(FileRef file, CancellationToken ct);
    Task DeleteAsync(FileRef file, CancellationToken ct);
    Task<Uri?> GetTemporaryUrlAsync(FileRef file, TimeSpan ttl, CancellationToken ct);
}
```

Adapter: file system, S3 dan yang kompatibel (MinIO, SeaweedFS), Azure Blob, Google Cloud Storage. Cek status pemeliharaan dan lisensi server S3 self-hosted sebelum memilih. File diperiksa tipe dan ukurannya, dipindai antivirus, dan diberi prefix per tenant.

## 11. Keamanan

- Login OIDC, MFA/passkey, SSO; klien mesin memakai client credentials.
- RBAC ditambah kebijakan berbasis atribut: izin per aksi, perusahaan, cabang, field, dan batas nominal approval.
- Segregation of duties: pembuat dokumen tidak boleh menyetujui sendiri.
- TLS di semua jalur, enkripsi at rest, rahasia di Key Vault / Secrets Manager / Vault.
- Audit trail append-only dengan rantai hash.
- Mengacu OWASP ASVS dan UU PDP (UU 27/2022); SBOM, pemindaian dependensi, dan penandatanganan rilis di CI.

## 12. Performa dan skalabilitas

| Target awal (diuji, bukan dijanjikan) | Nilai |
| --- | --- |
| API baca p95 | < 200 ms |
| Posting dokumen p95 (50 baris) | < 500 ms |
| Pengguna aktif per node 4 vCPU / 8 GB | 300–500 |

- Async penuh, paging di server, virtualisasi grid, compiled query, `HybridCache`.
- Laporan berat dan ekspor berjalan di worker, idealnya membaca read replica.
- Blazor Server menyimpan state per koneksi: perlu sticky session, pembatasan circuit, dan uji beban memori.
- Native AOT hanya untuk worker atau gateway kecil; host dengan plugin dan EF tetap JIT.

## 13. UI/UX, theme, dan multi-bahasa

- Layout workspace per peran, command palette (Ctrl+K), pencarian global, grid yang bisa disimpan, kanban, kalender, Gantt.
- Design token (warna, font, radius, kepadatan) disimpan per tenant; mode light, dark, dan mengikuti sistem; logo dan warna bisa diatur tanpa build ulang.
- `IStringLocalizer` dengan terjemahan di database atau file; bahasa awal Indonesia dan Inggris; dukungan RTL; format angka, tanggal, dan zona waktu per pengguna.
- Responsif, navigasi keyboard, target WCAG 2.2 AA.

## 14. Lokalisasi Indonesia: akuntansi dan pajak

**Akuntansi:** template CoA dan laporan untuk SAK Indonesia, SAK EP, SAK EMKM, dan opsi syariah. Laporan: neraca, laba rugi, arus kas, perubahan ekuitas, buku besar, umur piutang dan utang, serta rekonsiliasi fiskal.

| Pajak | Penanganan (nilai awal, wajib diverifikasi konsultan pajak) |
| --- | --- |
| PPN barang/jasa non-mewah | 12% × DPP nilai lain 11/12 × harga, efektif 11% (PMK 131/2024) |
| PPN barang mewah | 12% dari harga jual; PPnBM sesuai kelompok |
| PPh 21 | Tarif efektif rata-rata (TER) bulanan, perhitungan tahunan tarif Pasal 17 |
| PPh 22, 23, 4(2) | Aturan per jenis transaksi, bukti potong |
| PPh Badan | Tarif umum 22%, fasilitas sebagai parameter; skema final UMKM sesuai ketentuan berlaku |
| Coretax | Ekspor XML e-Faktur dan bukti potong sesuai template DJP; integrasi langsung lewat penyedia resmi (PJAP) |

Semua tarif, DPP, kode transaksi, dan pembulatan disimpan sebagai **aturan bertanggal berlaku**, bukan angka di kode. Transaksi lama tetap memakai aturan pada tanggalnya.

## 15. Laporan dan dashboard

- **Report Designer:** pilih sumber data, kolom, filter, grup, rumus; simpan, jadwalkan, kirim email.
- **Dashboard Builder:** widget drag-and-drop, KPI, drill-down sampai dokumen sumber, pembaruan live.
- **Dashboard bawaan:** eksekutif, keuangan, penjualan, persediaan, produksi, HR.
- Ekspor PDF, XLSX, CSV; endpoint OData atau view baca untuk Power BI, Metabase, atau Superset.
- Izin data berlaku sama di laporan seperti di layar transaksi.

## 16. AI, ML, LLM, dan reinforcement learning

| Kemampuan | Contoh | Teknologi |
| --- | --- | --- |
| ML prediktif | Forecast permintaan, anomali jurnal, risiko telat bayar | ML.NET, ONNX Runtime |
| LLM | Tanya data, baca faktur/PO, ringkasan, bantuan pengguna | Microsoft.Extensions.AI, Microsoft Agent Framework; Ollama atau API cloud |
| RAG | Jawaban dari SOP dan dokumen | pgvector atau Qdrant |
| RL | Saran reorder point, jadwal produksi, harga | Simulator lalu layanan Python terpisah, model diekspor ke ONNX |

Pagar pengaman: AI mengikuti izin pengguna; tidak menjalankan SQL bebas, hanya tool yang terdefinisi; aksi yang mengubah data butuh konfirmasi manusia; data pribadi disamarkan sebelum ke penyedia cloud; semua pemanggilan dicatat. RL baru dipakai setelah mengalahkan metode sederhana dalam simulasi dan mode bayangan.

## 17. IoT dan 3D/VR

- **IoT:** perangkat → MQTT (Mosquitto atau IoT Hub) → gateway `MQTTnet` → time-series (TimescaleDB, dengan cek lisensi fiturnya) → rules engine → work order atau notifikasi. Identitas per perangkat, TLS, buffer saat offline.
- **3D/VR:** digital twin gudang dan pabrik dengan three.js atau Babylon.js lewat JS interop; model glTF; lokasi rak terhubung ke data stok; WebXR untuk tur dan pelatihan VR. Tersedia tampilan 2D untuk perangkat ringan.

## 18. Deployment dan operasional

| Skala | Bentuk | Komponen |
| --- | --- | --- |
| Kecil | Satu server/VM, Docker Compose | Aplikasi, PostgreSQL, file system, reverse proxy |
| Menengah | 2–3 node + database terpisah | Load balancer, Valkey, object storage, worker |
| Besar | Kubernetes (AKS, EKS, GKE, on-prem) | Helm, autoscaling, database HA, message broker |

IIS dan Linux systemd juga didukung. Backup otomatis dengan uji restore berkala; usulan awal RPO 15 menit dan RTO 4 jam. Upgrade memakai migrasi expand–contract agar downtime minim. Health check memisahkan liveness dan readiness.

## 19. Dokumentasi dan kualitas

- Situs DocFX: panduan pengguna, admin, instalasi, API, pengembang plugin, lokalisasi pajak.
- Architecture Decision Record (ADR), diagram C4, contoh plugin, changelog, panduan kontribusi dan keamanan.
- Lisensi proyek disarankan **Apache 2.0** agar ramah bisnis dan plugin; pilih AGPL bila ingin modifikasi layanan SaaS wajib dibuka.
- Test: unit untuk aturan akuntansi dan pajak, integration di tiap database, E2E Playwright, uji beban k6.

## 20. Roadmap

Perkiraan kasar untuk tim 5–7 orang termasuk ahli akuntansi/pajak; perlu dihitung ulang setelah backlog rinci.

| Fase | Perkiraan | Hasil |
| --- | --- | --- |
| 0. Fondasi | 3 bulan | Kernel, tenancy, keamanan, UI shell, PostgreSQL dan SQLite |
| 1. MVP | 6 bulan | GL, AP/AR, penjualan, pembelian, stok, PPN, laporan inti |
| 2. Ekspansi | 6 bulan | Manufaktur, HR/payroll, designer, SQL Server, MySQL |
| 3. Platform | 4 bulan | Marketplace plugin, Oracle, Kubernetes, AI dasar |
| 4. Lanjutan | Bertahap | IoT, 3D/VR, reinforcement learning |

## 21. Risiko utama dan langkah pertama

| Risiko | Mitigasi |
| --- | --- |
| Cakupan terlalu luas | Selesaikan alur order-to-cash dan procure-to-pay dulu |
| Salah hitung pajak atau jurnal | Kasus uji dari akuntan, tinjauan tiap perubahan aturan |
| Lima database memperlambat tim | Mulai PostgreSQL; tambah provider bertahap dengan CI |
| Metadata membuat sistem lambat dan rumit | Batasi ke data non-kritis, cache definisi |
| Lisensi pustaka berubah | Bungkus di balik interface, audit lisensi di CI |

**Langkah pertama:** buat kerangka solusi, satu alur vertikal (Sales Order → Delivery → Invoice → Jurnal), dan ukur performanya sebelum menambah modul.
