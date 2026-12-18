# Perbandingan dengan Odoo dan ERPNext

Ditulis 2026-12-17 untuk menentukan apa yang dibangun berikutnya. Yang dibandingkan adalah ada tidaknya fitur, bukan mutunya. Bagus ERP jauh lebih muda dan belum punya pengguna produksi.

✅ ada · 🔶 sebagian · ⬜ belum · ? tidak diperiksa. Angka adalah versi yang direncanakan di [PLAN.md](https://github.com/DotNetVibeCoderz/Vibe_ERP/blob/main/Bagus.ERP/PLAN.md).

## Keuangan

| Fitur | Odoo | ERPNext | Bagus ERP | Rencana atau catatan |
| --- | :-: | :-: | :-: | --- |
| Buku besar, piutang, utang, aset, anggaran, rekening koran, tutup buku | ✅ | ✅ | ✅ |  |
| Nota kredit dan debit | ✅ | ✅ | ✅ | 0.2 |
| e-Faktur, PPh 21 (TER), BPJS | ? | ? | 🔶 | Bawaan, belum diperiksa konsultan pajak |
| Bukti potong pajak | ✅ | ✅ | ✅ | |
| Revaluasi saldo valas | ✅ | ✅ | ✅ | |
| Konsolidasi dengan eliminasi | ✅ | 🔶 | 🔶 | Eliminasi diusulkan; belum ada kurs rata-rata dan cadangan penjabaran |
| Pusat biaya dan dimensi akuntansi | ✅ | ✅ | 🔶 | Pusat biaya; belum ada dimensi lain |
| Pendapatan dan beban ditangguhkan, jurnal berulang | ✅ | ✅ | ✅ | |
| Termin cicilan, surat penagihan, permintaan pembayaran | ✅ | ✅ | ✅ | |
| Aturan pencocokan bank dan berkas pembayaran massal | ✅ | ✅ | 🔶 | Aturan dan daftar transfer untuk diekspor; belum ada format berkas khusus bank |
| Pinjaman, garansi bank, pemegang saham | ✅ | ✅ | ✅ | |
| Pembayaran daring (QRIS, virtual account, kartu) | ✅ | ✅ | ✅ | Midtrans, Xendit, DOKU, Duitku, dan iPaymu sudah tersedia; lainnya lewat plugin |
| Klaim biaya dan uang muka karyawan | ✅ | ✅ | ✅ | |
| Pelaporan ESG | ✅ | ⬜ | ⬜ | Nanti |
## Penjualan dan CRM

| Fitur | Odoo | ERPNext | Bagus ERP | Rencana atau catatan |
| --- | :-: | :-: | :-: | --- |
| Prospek, pipeline, penawaran sampai kas | ✅ | ✅ | ✅ |  |
| Kasir | ✅ | ✅ | 🔶 | Bisa luring, sif kasir. Belum ada meja restoran |
| Daftar harga | ✅ | ✅ | ✅ |  |
| Promosi, kupon, loyalitas | ✅ | ✅ | 🔶 | Promosi dan kupon; loyalitas sebagai contoh plugin |
| Langganan dan faktur berulang | ✅ | ✅ | ✅ | |
| Wiraniaga, wilayah, target, komisi | ✅ | ✅ | ✅ | |
| Paket produk, kontrak payung, kontrak | ✅ | ✅ | ✅ | |
| Penyewaan | ✅ | ⬜ | ✅ | Difakturkan sesuai hari pemakaian |
| Tanda tangan elektronik | ✅ | ⬜ | 🔶 | Tanda tangan goresan dengan hash dokumen; bukan tanda tangan tersertifikasi (PSrE) |
## Persediaan dan pembelian

| Fitur | Odoo | ERPNext | Bagus ERP | Rencana atau catatan |
| --- | :-: | :-: | :-: | --- |
| Biaya rata-rata dan FIFO, batch, rak, transfer, opname | ✅ | ✅ | ✅ |  |
| Permintaan, RFQ, pesanan, penerimaan, pencocokan tiga arah | ✅ | ✅ | ✅ |  |
| Titik pesan ulang dan saran | ✅ | ✅ | ✅ |  |
| Nomor seri, biaya perolehan | ✅ | ✅ | ✅ | |
| Varian, beberapa satuan per barang, tanggal kedaluwarsa | ✅ | ✅ | ✅ | |
| Reservasi, picking, packing, putaway, kurir | ✅ | ✅ | 🔶 | Reservasi, daftar ambil dan simpan, kurir; belum ada tahap packing |
| Layar barcode untuk petugas gudang | ✅ | 🔶 | ✅ | Hitung stok dengan pemindai atau kamera ponsel |
| Dropship, konsinyasi | ✅ | ✅ | 🔶 | Dropship; belum ada konsinyasi |
| Perbandingan penawaran pemasok, penilaian pemasok | 🔶 | ✅ | ✅ | |
## Produksi dan aset

| Fitur | Odoo | ERPNext | Bagus ERP | Rencana atau catatan |
| --- | :-: | :-: | :-: | --- |
| BOM, routing, perintah kerja, MRP, inspeksi | ✅ | ✅ | ✅ |  |
| Penjadwalan kapasitas terbatas | ✅ | ✅ | ✅ | |
| Kartu kerja dan layar lantai produksi, waktu henti | ✅ | ✅ | ✅ | |
| Subkontrak, produk samping, pembongkaran | ✅ | ✅ | ✅ | |
| Prakiraan dan jadwal induk produksi | ✅ | ✅ | ✅ | Permintaan rencana yang dihitung MRP |
| Perubahan rekayasa (PLM) | ✅ | 🔶 | 🔶 | Revisi daftar bahan; belum ada gambar atau persetujuan khusus |
| Pemeliharaan alat, perbaikan | ✅ | ✅ | ✅ | Perintah pencegahan dibuat saat jatuh tempo |
| Ketidaksesuaian, tindakan korektif, prosedur | 🔶 | ✅ | 🔶 | Ketidaksesuaian dengan penyebab dan pencegahan; belum ada prosedur |
| Armada | ✅ | ✅ | ✅ | |
## Karyawan

| Fitur | Odoo | ERPNext | Bagus ERP | Rencana atau catatan |
| --- | :-: | :-: | :-: | --- |
| Karyawan, kehadiran, cuti, penggajian | ✅ | ✅ | ✅ |  |
| THR, pinjaman karyawan, komponen gaji tambahan | 🔶 | ✅ | ✅ | |
| Sif, persetujuan lembur, aturan jatah cuti | ✅ | ✅ | ✅ | Sisa cuti terbawa lewat parameter |
| Rekrutmen, orientasi, keluar | ✅ | ✅ | ✅ | |
| Penilaian kinerja, pelatihan, keahlian | ✅ | ✅ | ✅ | |
| Layanan mandiri karyawan di ponsel | ✅ | ✅ | ✅ | Halaman saya: cuti, slip gaji, pengajuan |
## Jasa, pemasaran, situs web

| Fitur | Odoo | ERPNext | Bagus ERP | Rencana atau catatan |
| --- | :-: | :-: | :-: | --- |
| Proyek, tugas, timesheet, tiket | ✅ | ✅ | ✅ |  |
| Perjanjian tingkat layanan, klaim garansi | ✅ | ✅ | ✅ | Jam kalender, bukan jam kerja |
| Perencanaan staf, janji temu, layanan lapangan | ✅ | 🔶 | ✅ | |
| Portal pelanggan dan pemasok | ✅ | ✅ | ✅ | Faktur, pesanan, tautan bayar, tiket; pemasok mengonfirmasi pesanan |
| Situs web, toko, blog, forum, e-learning, live chat | ✅ | 🔶 | 🔶 | Toko di portal untuk pelanggan yang masuk. Tanpa pembuat situs, blog, atau forum; hubungkan lewat API |
| Pemasaran email, SMS, sosial, acara, survei | ✅ | 🔶 | 🔶 | Kampanye email dengan tautan berhenti berlangganan, dan survei; tanpa SMS atau acara |
## Platform

| Fitur | Odoo | ERPNext | Bagus ERP | Rencana atau catatan |
| --- | :-: | :-: | :-: | --- |
| Field kustom, tipe kustom, aturan persetujuan, dasbor dan laporan oleh pengguna | ✅ | ✅ | ✅ | Odoo: Studio |
| Urut, filter, dan kelompokkan daftar per kolom | ✅ | ✅ | ✅ | 0.2 |
| Tampilan tersimpan, kalender, perancang cetak | ✅ | ✅ | ✅ | |
| Otomasi alur kerja buatan pengguna | ✅ | ✅ | ✅ | Kanvas dengan cabang, perulangan, penantian, tugas orang, layanan web, dan webhook masuk; lihat [Alur kerja](workflows.md) |
| Lampiran dan komentar | ✅ | ✅ | ✅ |  |
| Manajemen dokumen, basis pengetahuan, spreadsheet | ✅ | 🔶 | 🔶 | Dokumen dengan versi dan masa berlaku, artikel untuk staf dan pelanggan; tanpa spreadsheet |
| Obrolan tim, telepon, WhatsApp | ✅ | 🔶 | 🔶 | Pesan WhatsApp lewat Cloud API; tanpa obrolan atau telepon |
| Asisten AI | ✅ | ? | ✅ |  |
| IoT | ✅ | ? | ✅ | HTTP dan MQTT |
| Gudang 3D | ? | ? | ✅ |  |
| REST, gRPC, pembaruan langsung, webhook, SDK enam bahasa | 🔶 | 🔶 | ✅ |  |
| Pasar add-on | ✅ | ✅ | 🔶 | Katalog plugin dengan unduhan yang diperiksa; tanpa toko berbayar |
| Alat BI (OData, view baca) | 🔶 | 🔶 | ✅ | Feed OData v4, hanya baca |
| Tanya dokumen, membaca faktur pemasok | 🔶 | ? | ✅ | Dengan model AI pilihan Anda |
| Passkey | ✅ | ? | ✅ | |
| Bahasa kanan-ke-kiri | ✅ | ✅ | 🔶 | Tata letak siap; belum ada terjemahan kanan-ke-kiri |
| Aplikasi desktop | ⬜ | ⬜ | 🔶 | Gudang dalam 3D; pekerjaan lain tetap di browser |
| MySQL, MariaDB | ⬜ | ✅ | ✅ | Migrasi yang sama untuk keduanya, diuji di CI pada MySQL 8.4 dan MariaDB 11.4 |
| Oracle | ⬜ | ⬜ | ⬜ | Tidak direncanakan: penyedia EF Core 10-nya tidak berlisensi permisif |
| Paket negara | ✅ | ✅ | 🔶 | Hanya Indonesia |
## Sumber dan batasan

- Odoo: [daftar aplikasi](https://www.odoo.com/page/all-apps) dan indeks dokumentasi 19.0 untuk [keuangan](https://www.odoo.com/documentation/19.0/applications/finance.html) serta [rantai pasok](https://www.odoo.com/documentation/19.0/applications/inventory_and_mrp.html). Sebagian fitur Odoo memerlukan edisi Enterprise berbayar; halaman itu tidak menyebutkan yang mana.
- ERPNext: nama tipe dokumen di repositori publik [erpnext](https://github.com/frappe/erpnext) dan [hrms](https://github.com/frappe/hrms), serta dokumentasinya. Hanya nama yang dibaca. Keduanya berlisensi GPL atau sejenis, jadi tidak ada kode yang dibaca atau disalin.
- Kedua produk tidak dipasang untuk perbandingan ini. Bila sumber tidak rinci, tanda didasarkan pada pengetahuan umum dan bisa sudah usang. Koreksi dipersilakan.
