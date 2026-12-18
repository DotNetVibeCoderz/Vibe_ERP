# Roadmap · Peta jalan

Status: ✅ done · selesai, 🔶 partly · sebagian, ⬜ not started · belum. Details in [Progress.md](Progress.md).

## 0.1 First release · Rilis pertama ✅

Kernel, seven modules, Indonesian localization, web application, API, SDKs, CLI, templates, AI assistant, IoT, 3D warehouse.

## 0.2 Ready for a pilot · Siap uji coba

Goal: one real company runs next to its current system for two closed months.
Sasaran: satu perusahaan nyata berjalan berdampingan dengan sistem lamanya selama dua kali tutup bulan.

- ⬜ Tax consultant reviews rates, e-Faktur XML and PPh 21 · Konsultan pajak memeriksa tarif, XML e-Faktur, dan PPh 21
- ⬜ Import an e-Faktur file into Coretax · Mengimpor berkas e-Faktur ke Coretax
- ✅ Sales and purchase returns, credit and debit notes · Retur dan nota kredit/debit
- ✅ Multi-factor sign-in, then OIDC single sign-on · Autentikasi multi-faktor, lalu SSO OIDC
- ✅ Run the containers, compose file and S3/Azure storage · Menjalankan kontainer, compose, dan penyimpanan S3/Azure
- ✅ Load test with 300 users and 50-line documents · Uji beban 300 pengguna dan dokumen 50 baris
- ✅ Time zone per company · Zona waktu per perusahaan
- ✅ E-mail for notifications and scheduled reports · Email untuk notifikasi dan laporan terjadwal
- ✅ Sort, filter, group, page and continuous scrolling per column in every list · Urut, filter, kelompok, halaman, dan gulir terus per kolom di setiap daftar
- ✅ Antivirus check on uploads · Pemindaian antivirus pada unggahan
- ⬜ Independent security review · Tinjauan keamanan independen

## 0.3 Custom Development Support · Dukungan pengembangan kustom

Goal: a developer builds, tests and deploys a solution on Bagus ERP without reading its source.
Sasaran: pengembang membangun, menguji, dan memasang solusi di atas Bagus ERP tanpa membaca kode sumbernya.

Rules for all of it: custom code gets the rights of the signed-in user or of a scoped API key, never more; it calls the public SDK or the plugin contracts, never the database of another module; generated code is shown and confirmed before it is written or run; secrets are kept encrypted, not in plain project files.
Aturan untuk semuanya: kode kustom hanya mendapat hak pengguna yang masuk atau kunci API berlingkup; memakai SDK publik atau kontrak plugin, bukan basis data modul lain; kode hasil generate ditampilkan dan disetujui sebelum ditulis atau dijalankan; rahasia disimpan terenkripsi.

**Templates · Templat**
- ✅ Independent solutions through the SDK or API, in C#, TypeScript, Python, Go and Java: web app, service, console job, webhook receiver · Solusi mandiri lewat SDK/API dalam lima bahasa
- ✅ Modules on Bagus ERP: web part (component, widget), function, page, workflow · Modul di atas Bagus ERP: webpart (komponen, widget), fungsi, halaman, alur kerja
- ✅ The extension points these need: dashboard widgets, page zones, functions and workflow steps from a plugin · Titik ekstensi yang dibutuhkan

**Custom Development Gallery**
- ✅ Web (Blazor) and desktop for Windows, macOS and Linux (Avalonia), with running examples and their source · Web (Blazor) dan desktop (Avalonia), berisi contoh yang berjalan beserta kodenya

**Bagus App Generator (BagusAppGen)**, an Avalonia code editor with the assistant *Jack - The Code Bender*
- ✅ Editor: folders and files, line numbers on or off, go to line, language choice (default C#), status bar, log panel · Editor: folder dan berkas, nomor baris, ke baris, pilihan bahasa, bilah status, panel log
- ✅ New project (blank or from a template), open, close, build, run, deploy · Proyek baru (kosong atau dari templat), buka, tutup, build, run, deploy
- ✅ Chat panel on the right: resize, hide, attach images, Ctrl+Enter, clear thread, choose the model · Panel chat di kanan: ubah lebar, sembunyikan, lampirkan gambar, Ctrl+Enter, bersihkan, pilih model
- ✅ Microsoft.Extensions.AI with Azure OpenAI, OpenAI, Claude, Gemini, Ollama and DeepSeek; model, key, endpoint, temperature and system prompt in app.config, editable in the app · Enam penyedia LLM, pengaturan di app.config dan bisa diubah di aplikasi
- ✅ AI functions: project files, build and errors, Bagus ERP types, endpoints and SDK samples, SearchInternet (Tavily), ScrapeWebPage, MathCalculation, date and time · Fungsi AI untuk berkas proyek, build, metadata ERP, pencarian internet, baca halaman web, hitung, tanggal dan waktu

**Extensions for VS Code and Visual Studio · Ekstensi VS Code dan Visual Studio**, with the useful ideas of SharePoint Designer
- ✅ Connect to one or more ERP sites; site summary with status, version, modules, users and health · Sambungan ke beberapa situs ERP; ringkasan status, versi, modul, kesehatan
- 🔶 Navigation of record types, fields, permissions, pages, reports, workflows and plugins (permissions per type are not shown) · Navigasi tipe, field, izin, halaman, laporan, alur kerja, plugin
- 🔶 Data browser: query, filter, view, edit as the signed-in user, copy as SDK code (search and edit; no filter per column in the editors) · Peramban data: kueri, filter, ubah sebagai pengguna yang masuk, salin sebagai kode SDK
- 🔶 New plugin, type, page, widget, function and workflow from templates; designer for custom fields (no designer for custom fields in the editors) · Item baru dari templat; perancang field kustom
- 🔶 The visual workflow designer below, opened from a `.workflow.json` file or from a site (in VS Code on the canvas itself, in Visual Studio through the browser) · Perancang alur kerja visual di bawah, dibuka dari berkas atau dari situs
- 🔶 Debug: start a local ERP with the plugin loaded and attach; watch events, webhooks, logs and the outbox (events yes; no live log, and debugging was not tried with the C# extension installed) · Debug: jalankan ERP lokal dengan plugin lalu attach; pantau event, webhook, log, outbox
- ✅ Test: run plugin tests against a throwaway database, API console, sample data · Uji dengan basis data sementara, konsol API, data contoh
- 🔶 Package, check compatibility, deploy to a site, roll back (no compatibility check before deployment) · Paketkan, periksa kecocokan, pasang, kembalikan
- 🔶 Snippets, completion for type keys and field names, warnings for broken rules such as a tax rate in code (type keys and events; no field names yet) · Cuplikan, pelengkapan kunci tipe dan field, peringatan aturan

**Visual workflow designer · Perancang alur kerja visual**, of the kind of Nintex, K2 and n8n, from simple to complex
- ✅ First engine: start on an event, on a schedule or by hand; steps in a row (function, create, update, act, notify, event) with conditions; try without saving; run history · Mesin pertama: langkah berurutan dengan syarat, uji coba, riwayat
- ✅ One canvas for the web, VS Code and Visual Studio: drag nodes from a palette, connect, zoom, undo, copy, auto-arrange, keyboard use, and checks while drawing · Satu kanvas untuk web, VS Code, dan Visual Studio: seret, sambungkan, perbesar, urungkan, rapikan otomatis, papan ketik, pemeriksaan langsung
- ✅ Engine on a graph that can wait for days and survives a restart; existing workflows are converted · Mesin berbasis graf yang bisa menunggu berhari-hari dan tahan restart; alur kerja lama dikonversi
- ✅ Flow control: if, switch, parallel and join, loop over records or lines, delay, wait until a date, wait for an event, sub-workflow, stop · Kendali alur: jika, pilihan, paralel dan gabung, perulangan, tunda, tunggu tanggal atau event, sub-alur, berhenti
- ✅ People: task with a form and choices, assign to user, role, manager or by expression, one or all must answer, reminder, escalation, delegation; my tasks page. Document approval limits stay in force · Tugas orang: formulir dan pilihan, penugasan, satu atau semua menjawab, pengingat, eskalasi, delegasi; halaman tugas saya. Batas persetujuan dokumen tetap berlaku
- ✅ Actions: find records, create, update, submit/post/cancel, convert, run report, make PDF, attach file, email, notification, publish event, call function, ask the AI model · Aksi: cari, buat, ubah, proses dokumen, konversi, laporan, PDF, lampiran, email, notifikasi, event, fungsi, model AI
- ✅ Connections: HTTP request with stored credentials (encrypted, host allow-list, no private addresses), incoming webhook start; ready-made connectors as functions from plugins · Koneksi: permintaan HTTP dengan kredensial tersimpan, pemicu webhook masuk; konektor siap pakai sebagai fungsi dari plugin
- ✅ Data: variables, mapping with expression help and field picker, start form · Data: variabel, pemetaan dengan bantuan ekspresi dan pemilih field, formulir awal
- ✅ Reliability: retry and error path per node, timeout, draft and published versions, running instances keep their version · Keandalan: coba ulang dan jalur galat per node, batas waktu, versi draf dan terbit
- ✅ Debug: run with sample data, show input and output on each node, follow a live run on the canvas, run again from a failed node · Debug: jalankan dengan data contoh, masukan dan keluaran tiap node, ikuti jalannya di kanvas, ulangi dari node gagal
- ✅ Templates: purchase approval, late payment reminder, new customer, leave request, stock shortage, incoming web order · Templat alur siap pakai

## 0.4 Deeper · Pendalaman

- ✅ Revaluation of open foreign balances · Revaluasi saldo valas
- ✅ Withholding slips, PPnBM, PPh for employees without NPWP · Bukti potong, PPnBM, PPh karyawan tanpa NPWP
- ✅ Eliminations in consolidation · Eliminasi konsolidasi
- ✅ Serial numbers, landed cost, production scheduling · Nomor seri, biaya perolehan, penjadwalan produksi
- ✅ Print templates, saved list views, calendar · Templat cetak, tampilan daftar tersimpan, kalender
- ✅ Offline point of sale · Kasir luring
- ✅ Sales commission · Komisi penjualan

## Closing the gap · Mengejar kelengkapan

What Odoo or ERPNext have and Bagus ERP does not, from the [comparison](docs/en/comparison.md). Order may change with what pilot users need.
Yang ada di Odoo atau ERPNext dan belum ada di sini, dari [perbandingan](docs/id/comparison.md). Urutan bisa berubah mengikuti kebutuhan pengguna uji coba.

### 0.5 Finance and sales · Keuangan dan penjualan

- 🔶 Cost centers (done) and accounting dimensions · Pusat biaya dan dimensi akuntansi
- ✅ Deferred revenue and expense, recurring journals and invoices, subscriptions · Pendapatan/beban ditangguhkan, jurnal dan faktur berulang, langganan
- 🔶 Instalment terms, reminders, payment requests (done); online payments (QRIS, virtual account) need a provider plugin · Termin cicilan, penagihan, permintaan pembayaran, pembayaran daring
- 🔶 Bank matching rules, a transfer list (no bank-specific files), loans, bank guarantees, shareholders · Aturan pencocokan bank, berkas pembayaran massal, pinjaman, garansi bank, pemegang saham
- ✅ Expense claims and cash advances · Klaim biaya dan uang muka
- 🔶 Promotions, coupons (loyalty is a sample plugin), bundles, blanket orders, contracts · Promosi, kupon, loyalitas, paket, kontrak payung
- 🔶 Salespeople, territories, targets, cashier shifts (done); restaurant tables · Wiraniaga (selesai), wilayah, target; sif kasir dan meja restoran

### 0.6 Supply chain · Rantai pasok

- ✅ Variants, several units per item, expiry dates · Varian, beberapa satuan, tanggal kedaluwarsa
- 🔶 Reservation, picking, putaway, carriers, barcode screen (done); a separate packing step · Reservasi, picking, packing, putaway, layar barcode, kurir
- 🔶 Dropshipping, subcontracting, by-products, disassembly (done); consignment · Dropship, konsinyasi, subkontrak, produk samping, pembongkaran
- ✅ Comparison of supplier quotations, supplier scorecard · Perbandingan penawaran dan penilaian pemasok
- ✅ Job cards, shop floor screen, downtime, master production schedule, engineering changes · Kartu kerja, layar produksi, waktu henti, jadwal induk, perubahan rekayasa
- ✅ Equipment maintenance, repairs, non-conformance and corrective action · Pemeliharaan, perbaikan, ketidaksesuaian dan tindakan korektif

### 0.7 People and services · Karyawan dan jasa

- ✅ THR, employee loans, pay components, shifts, overtime approval, leave rules · THR, pinjaman, komponen gaji, sif, persetujuan lembur, aturan cuti
- ✅ Recruitment, onboarding, exit, appraisals, training, skills, self-service portal · Rekrutmen, orientasi, keluar, penilaian, pelatihan, keahlian, portal mandiri
- ✅ Service levels, warranty, staff planning, appointments, field service · Tingkat layanan, garansi, perencanaan staf, janji temu, layanan lapangan
- ✅ Fleet, rental, electronic signature · Armada, penyewaan, tanda tangan elektronik

### 0.8 Outside the company · Ke luar perusahaan

- ✅ Customer and supplier portal, web shop · Portal pelanggan dan pemasok, toko daring
- ✅ Campaigns by e-mail, surveys, WhatsApp connector · Kampanye email, survei, konektor WhatsApp
- ✅ Document management, knowledge base · Manajemen dokumen, basis pengetahuan

Not planned · Tidak direncanakan: website builder, blog, forum, e-learning, telephone exchange, spreadsheet editor. Connect existing products through the API · Hubungkan produk yang ada lewat API.

## 1.0 Platform

- ✅ MySQL and MariaDB provider (Microting.EntityFrameworkCore.MySql, MIT) · Penyedia MySQL dan MariaDB
- ❌ Oracle provider: not built, its EF Core 10 provider is under Oracle's terms · Penyedia Oracle: tidak dibuat, penyedia EF Core 10-nya memakai ketentuan Oracle
- ✅ Plugin migrations and a plugin catalogue · Migrasi plugin dan katalog plugin
- ✅ Document questions (RAG), reading purchase invoices · Tanya dokumen (RAG), membaca faktur pembelian
- ✅ OData or read views for BI tools · OData atau view baca untuk alat BI
- ✅ Desktop application with 3D · Aplikasi desktop dengan 3D
- ✅ Reinforcement learning for reorder points, only after it beats the simple method in simulation: tried, it lost, the formula stays · RL untuk titik pesan ulang, hanya bila mengalahkan metode sederhana di simulasi: dicoba, kalah, rumus tetap dipakai
- ✅ WebXR warehouse tour · Tur gudang WebXR

Also in 1.0 · Juga di 1.0: passkeys, right-to-left layout, Google Cloud Storage, hourly sensor history, an Aspire app host, a DocFX site, an automated WCAG 2.1 AA check · passkey, tata letak kanan-ke-kiri, Google Cloud Storage, riwayat sensor per jam, host Aspire, situs DocFX, pemeriksaan WCAG 2.1 AA otomatis.
