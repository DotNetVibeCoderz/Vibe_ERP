# Akuntansi dan pajak

> Semua tarif dan tabel adalah nilai awal. Minta konsultan pajak memeriksanya sebelum Anda melaporkan apa pun.

## Yang dicatat saat posting

| Dokumen | Debit | Kredit |
| --- | --- | --- |
| Penerimaan barang | 1310 Persediaan | 2120 Barang diterima belum difaktur |
| Faktur pembelian | 2120 dan 1410 PPN masukan | 2110 Utang usaha |
| Pengiriman | 5110 Harga pokok penjualan | 1310 Persediaan |
| Faktur penjualan | 1210 Piutang usaha | 4110/4120 Pendapatan dan 2210 PPN keluaran |
| Pembayaran diterima | Kas atau bank, serta 1420 bila pelanggan memotong PPh | 1210 Piutang usaha |
| Pembayaran keluar | 2110 Utang usaha | Kas atau bank, serta 2230 untuk PPh yang Anda potong |
| Perintah kerja, bahan | 1320 Barang dalam proses | 1310 Persediaan, serta 5140 untuk biaya konversi |
| Perintah kerja, barang jadi | 1310 Persediaan | 1320 Barang dalam proses |
| Retur penjualan | 1310 Persediaan, sebesar harga pokok pengirimannya | 5110 Harga pokok penjualan |
| Nota kredit | 4110/4120 Pendapatan dan 2210 PPN keluaran | 1210 Piutang usaha. Kelebihan dari sisa tagihan menjadi utang kepada pelanggan |
| Retur pembelian | 2120 Barang diterima belum difaktur | 1310 Persediaan; selisih harga pokok masuk ke 5120 |
| Nota debit | 2110 Utang usaha. Kelebihan dari sisa utang menjadi tagihan kepada pemasok | 2120 atau beban, serta 1410 PPN masukan |
| Penyusutan | 6310 Beban penyusutan | Akumulasi penyusutan |
| Biaya perolehan | 1310 Persediaan, dan 5110 untuk barang yang sudah terjual | Akun beban tempat ongkos angkut atau bea dibukukan |
| Komisi penjualan | 6235 Beban komisi | 2340, atau 2110 bila tenaga penjual punya mitra |
| Revaluasi valas | 1210, 2110, atau akun bank | 7120 Selisih kurs belum direalisasi; dibalik keesokan harinya |
| Penggajian | 6110, 6120 Beban | 2310, 2220, 2320 Utang |

Akun dicari lewat **kunci sistem** pada akun, bukan nomornya, jadi Anda bebas mengganti penomoran. Selisih harga antara penerimaan dan faktur masuk ke 5120. Pembayaran tanpa faktur dibukukan sebagai uang muka. Selisih kurs dibukukan saat faktur mata uang asing dibayar.

Setiap jurnal seimbang, berada di periode yang terbuka, dan tidak bisa diubah setelah diposting. Koreksi dilakukan dengan jurnal balik.

## Harga pokok persediaan

Setiap barang memakai rata-rata bergerak atau FIFO. Stok tidak bisa negatif: pengiriman yang membutuhkan lebih dari stok tersedia ditolak seluruhnya, termasuk saat beberapa orang memposting bersamaan.

## PPN

| Kode | Aturan sejak 1 Januari 2025 | Kode transaksi |
| --- | --- | --- |
| `PPN` | 12% dari 11/12 harga, efektif 11% | 04 |
| `PPN-MEWAH` | 12% dari harga | 01 |
| `PPN-EKSPOR` | 0% | |
| `NON-PPN` | Tidak ada | 08 |

Buka **Keuangan > Aturan pajak** untuk melihat barisnya. Untuk memberlakukan tarif baru, **tambahkan baris** dengan tanggal mulainya. Tanggal dokumen menentukan baris mana yang dipakai. Jangan mengubah baris lama, karena dokumen lampau tidak akan cocok lagi dengan laporannya.

PPnBM punya tarif sendiri pada baris aturan pajak. PPnBM dibukukan terpisah dari PPN (2240) dan menjadi bagian biaya bagi pembeli. Tarif PPnBM tidak diisi dari awal karena berbeda menurut jenis barang.

## Pajak yang dipotong

`PPH23` (2%) dan `PPH4-2` (10%) diisi pada pembayaran dan dibukukan sebagai utang; PPh yang dipotong pelanggan menjadi pajak dibayar di muka. Isi kode pajak dan DPP pada pembayaran, lalu jumlahnya dihitung dan **bukti potong** dibuat. **Lokalisasi Indonesia > e-Faktur** mengekspor bukti potong yang Anda terbitkan sebagai XML untuk Coretax (BPU). Seperti berkas e-Faktur, berkas ini belum pernah diimpor ke Coretax.

## PPh 21 dan BPJS

PPh 21 bulanan memakai tarif efektif rata-rata (TER A, B, dan C) menurut status keluarga. Bulan Desember, atau bulan terakhir karyawan, dihitung ulang setahun dengan tarif Pasal 17. Karyawan tanpa NPWP atau NIK dipotong 20% lebih tinggi. Tambahan itu dan PTKP berupa parameter dengan tanggal berlaku. Tarif dan batas upah BPJS berupa parameter dengan tanggal berlaku.

## e-Faktur

**Lokalisasi Indonesia > e-Faktur** membuat berkas XML dari faktur penjualan terposting dalam satu periode untuk diimpor ke Coretax. Berkasnya mengikuti struktur yang dipublikasikan, tetapi belum divalidasi terhadap skema resmi dan belum pernah diimpor ke Coretax. Cobalah dulu dengan beberapa faktur.

## Laporan keuangan

Laba rugi, neraca, arus kas, perubahan ekuitas, neraca saldo, buku besar, umur piutang dan utang, serta rekonsiliasi fiskal. Catat koreksi untuk SPT sebagai jurnal di buku **Fiskal**: rekonsiliasi menampilkan angka komersial, koreksi, dan fiskal berdampingan, sedangkan laporan komersial tidak berubah. Neraca saldo, laba rugi, dan neraca konsolidasi menjumlahkan beberapa perusahaan, dengan satu kolom untuk eliminasi. Lihat di bawah.

## Konsolidasi

1. Pada data pelanggan atau pemasok yang mewakili perusahaan dalam grup Anda sendiri, pilih perusahaannya di **Perusahaan grup**.
2. **Keuangan > Tutup buku > Usulkan eliminasi** membandingkan utang piutang dan penjualan antarperusahaan, lalu membuat draf jurnal di buku **Konsolidasi**. Laporan tiap perusahaan mengabaikan buku itu. Laporan antarperusahaan menampilkan selisih yang harus diselesaikan dulu.
3. Laba atas barang yang masih menjadi persediaan di dalam grup dan investasi pada anak perusahaan tidak diusulkan: tambahkan jurnalnya sendiri.

Perusahaan dengan mata uang lain dijabarkan dengan kurs terakhir. Kurs rata-rata untuk laba rugi dan cadangan penjabaran belum didukung.

## Pusat biaya

Pusat biaya adalah bagian perusahaan yang bertanggung jawab atas pendapatan dan biayanya: cabang, departemen, lini produk. Pilih pada dokumen penjualan dan pembelian, pada baris jurnal, dan pada karyawan; baris pendapatan dan beban mendapatkannya, piutang dan persediaan tidak. **Wajib pusat biaya** pada akun menolak posting tanpa pusat biaya. *Laba rugi per pusat biaya* menampilkan satu kolom per pusat biaya, dan anggaran bisa dibuat untuk satu pusat biaya.

## Pendapatan dan biaya per bulan

Pada baris faktur, **Dibagi per bulan** menaruh jumlahnya di neraca (2410 untuk pendapatan, 1430 untuk biaya dibayar di muka) lalu memindahkan bagian yang sama ke pendapatan atau beban pada akhir setiap bulan, mulai bulan faktur. Semua bagian diposting bersama faktur dengan tanggal akhir bulannya, sehingga membatalkan faktur menarik semuanya. Baris barang yang diterima tidak bisa dibagi, dan nota kredit atas faktur seperti itu ditolak: batalkan lalu buat ulang.

## Rekening koran

Baris dicocokkan dengan jurnal yang jumlahnya sama dalam tiga hari. **Aturan bank** membukukan yang tidak dijelaskan jurnal, misalnya biaya administrasi dan bunga, menurut kata di keterangan; kata terpanjang yang cocok yang dipakai. Draf rekening koran tidak memegang pencocokan. *Pembayaran untuk dikirim ke bank* memuat pembayaran keluar beserta data rekening tiap mitra, untuk diekspor dan diunggah.

## Pinjaman

Pinjaman punya jadwal angsuran bulanan, anuitas atau pokok tetap. Posting membukukan uang yang diterima (2510); **Bayar angsuran** membukukan pokok dan bunga (7210). Garansi bank dan daftar pemegang saham disimpan sebagai data dengan laporannya sendiri.

## Menutup bulan

1. Posting atau batalkan dokumen yang masih terbuka.
2. Rekonsiliasi rekening koran.
3. Jalankan penyusutan, penggajian, dan komisi penjualan. Pastikan dokumen berulang sudah berjalan dan salinannya diposting. Pilih **Revaluasi valas** bila ada saldo valas yang masih terbuka.
4. Pastikan nilai persediaan sama dengan akun 1310, dan laporan umur sama dengan 1210 dan 2110.
5. Tutup periodenya.
