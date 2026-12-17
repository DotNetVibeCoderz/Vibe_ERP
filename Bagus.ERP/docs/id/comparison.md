# Perbandingan dengan Odoo dan ERPNext

Ditulis 2026-12-17 untuk menentukan apa yang dibangun berikutnya. Yang dibandingkan adalah ada tidaknya fitur, bukan mutunya. Bagus ERP jauh lebih muda dan belum punya pengguna produksi.

✅ ada · 🔶 sebagian · ⬜ belum · ? tidak diperiksa. Angka adalah versi yang direncanakan di [PLAN.md](../../PLAN.md).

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
| Pembayaran daring (QRIS, virtual account, kartu) | ✅ | ✅ | 🔶 | Tautan bayar dan konfirmasi bertanda tangan; penyedia lewat plugin |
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
| Penyewaan | ✅ | ⬜ | ⬜ | 0.7 |
| Tanda tangan elektronik | ✅ | ⬜ | ⬜ | 0.7 |
## Persediaan dan pembelian

| Fitur | Odoo | ERPNext | Bagus ERP | Rencana atau catatan |
| --- | :-: | :-: | :-: | --- |
| Biaya rata-rata dan FIFO, batch, rak, transfer, opname | ✅ | ✅ | ✅ |  |
| Permintaan, RFQ, pesanan, penerimaan, pencocokan tiga arah | ✅ | ✅ | ✅ |  |
| Titik pesan ulang dan saran | ✅ | ✅ | ✅ |  |
| Nomor seri, biaya perolehan | ✅ | ✅ | ✅ | |
| Varian, beberapa satuan per barang, tanggal kedaluwarsa | ✅ | ✅ | ✅ | |
| Reservasi, picking, packing, putaway, kurir | ✅ | ✅ | 🔶 | Reservasi, daftar ambil dan simpan, kurir; belum ada tahap packing |
| Layar barcode untuk petugas gudang | ✅ | 🔶 | ⬜ | Barcode tersimpan dan dipakai di kasir; 0.6 |
| Dropship, konsinyasi | ✅ | ✅ | ⬜ | Nanti |
| Perbandingan penawaran pemasok, penilaian pemasok | 🔶 | ✅ | ✅ | |
## Produksi dan aset

| Fitur | Odoo | ERPNext | Bagus ERP | Rencana atau catatan |
| --- | :-: | :-: | :-: | --- |
| BOM, routing, perintah kerja, MRP, inspeksi | ✅ | ✅ | ✅ |  |
| Penjadwalan kapasitas terbatas | ✅ | ✅ | ✅ | |
| Kartu kerja dan layar lantai produksi, waktu henti | ✅ | ✅ | 🔶 | Waktu henti pada perintah pemeliharaan; belum ada kartu kerja |
| Subkontrak, produk samping, pembongkaran | ✅ | ✅ | 🔶 | Produk samping dan pembongkaran; belum ada subkontrak |
| Prakiraan dan jadwal induk produksi | ✅ | ✅ | 🔶 | Baru prakiraan permintaan; 0.6 |
| Perubahan rekayasa (PLM) | ✅ | 🔶 | ⬜ | 0.6 |
| Pemeliharaan alat, perbaikan | ✅ | ✅ | ✅ | Perintah pencegahan dibuat saat jatuh tempo |
| Ketidaksesuaian, tindakan korektif, prosedur | 🔶 | ✅ | 🔶 | Ketidaksesuaian dengan penyebab dan pencegahan; belum ada prosedur |
| Armada | ✅ | ✅ | ⬜ | 0.7 |
## Karyawan

| Fitur | Odoo | ERPNext | Bagus ERP | Rencana atau catatan |
| --- | :-: | :-: | :-: | --- |
| Karyawan, kehadiran, cuti, penggajian | ✅ | ✅ | ✅ |  |
| THR, pinjaman karyawan, komponen gaji tambahan | 🔶 | ✅ | ⬜ | 0.7 |
| Sif, persetujuan lembur, aturan jatah cuti | ✅ | ✅ | 🔶 | Baru jam lembur; 0.7 |
| Rekrutmen, orientasi, keluar | ✅ | ✅ | ⬜ | 0.7 |
| Penilaian kinerja, pelatihan, keahlian | ✅ | ✅ | ⬜ | 0.7 |
| Layanan mandiri karyawan di ponsel | ✅ | ✅ | 🔶 | Halaman web muat di ponsel, belum ada portal pribadi; 0.7 |
## Jasa, pemasaran, situs web

| Fitur | Odoo | ERPNext | Bagus ERP | Rencana atau catatan |
| --- | :-: | :-: | :-: | --- |
| Proyek, tugas, timesheet, tiket | ✅ | ✅ | ✅ |  |
| Perjanjian tingkat layanan, klaim garansi | ✅ | ✅ | ⬜ | 0.7 |
| Perencanaan staf, janji temu, layanan lapangan | ✅ | 🔶 | ⬜ | 0.7 |
| Portal pelanggan dan pemasok | ✅ | ✅ | ⬜ | 0.8 |
| Situs web, toko, blog, forum, e-learning, live chat | ✅ | 🔶 | ⬜ | 0.8: toko dan portal. Pembuat situs tidak direncanakan; hubungkan lewat API |
| Pemasaran email, SMS, sosial, acara, survei | ✅ | 🔶 | ⬜ | 0.8: kampanye dan survei |
## Platform

| Fitur | Odoo | ERPNext | Bagus ERP | Rencana atau catatan |
| --- | :-: | :-: | :-: | --- |
| Field kustom, tipe kustom, aturan persetujuan, dasbor dan laporan oleh pengguna | ✅ | ✅ | ✅ | Odoo: Studio |
| Urut, filter, dan kelompokkan daftar per kolom | ✅ | ✅ | ✅ | 0.2 |
| Tampilan tersimpan, kalender, perancang cetak | ✅ | ✅ | ✅ | |
| Otomasi alur kerja buatan pengguna | ✅ | ✅ | ✅ | Kanvas dengan cabang, perulangan, penantian, tugas orang, layanan web, dan webhook masuk; lihat [Alur kerja](workflows.md) |
| Lampiran dan komentar | ✅ | ✅ | ✅ |  |
| Manajemen dokumen, basis pengetahuan, spreadsheet | ✅ | 🔶 | ⬜ | 0.8 |
| Obrolan tim, telepon, WhatsApp | ✅ | 🔶 | ⬜ | 0.8: WhatsApp dan obrolan lewat konektor |
| Asisten AI | ✅ | ? | ✅ |  |
| IoT | ✅ | ? | ✅ | HTTP dan MQTT |
| Gudang 3D | ? | ? | ✅ |  |
| REST, gRPC, pembaruan langsung, webhook, SDK lima bahasa | 🔶 | 🔶 | ✅ |  |
| Pasar add-on | ✅ | ✅ | ⬜ | 1.0: katalog plugin |
| Paket negara | ✅ | ✅ | 🔶 | Hanya Indonesia |
## Sumber dan batasan

- Odoo: [daftar aplikasi](https://www.odoo.com/page/all-apps) dan indeks dokumentasi 19.0 untuk [keuangan](https://www.odoo.com/documentation/19.0/applications/finance.html) serta [rantai pasok](https://www.odoo.com/documentation/19.0/applications/inventory_and_mrp.html). Sebagian fitur Odoo memerlukan edisi Enterprise berbayar; halaman itu tidak menyebutkan yang mana.
- ERPNext: nama tipe dokumen di repositori publik [erpnext](https://github.com/frappe/erpnext) dan [hrms](https://github.com/frappe/hrms), serta dokumentasinya. Hanya nama yang dibaca. Keduanya berlisensi GPL atau sejenis, jadi tidak ada kode yang dibaca atau disalin.
- Kedua produk tidak dipasang untuk perbandingan ini. Bila sumber tidak rinci, tanda didasarkan pada pengetahuan umum dan bisa sudah usang. Koreksi dipersilakan.
