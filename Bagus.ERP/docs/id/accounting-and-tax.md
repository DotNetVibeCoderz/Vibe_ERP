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
| Penggajian | 6110, 6120 Beban | 2310, 2220, 2320 Utang |

Akun dicari lewat **kunci sistem** pada akun, bukan nomornya, jadi Anda bebas mengganti penomoran. Selisih harga antara penerimaan dan faktur masuk ke 5120. Pembayaran tanpa faktur dibukukan sebagai uang muka. Selisih kurs dibukukan saat faktur mata uang asing dibayar. Saldo mata uang asing yang masih terbuka belum dinilai ulang pada akhir bulan.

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

PPnBM belum dihitung.

## Pajak yang dipotong

`PPH23` (2%) dan `PPH4-2` (10%) diisi pada pembayaran dan dibukukan sebagai utang; PPh yang dipotong pelanggan menjadi pajak dibayar di muka. Bukti potong belum dihasilkan.

## PPh 21 dan BPJS

PPh 21 bulanan memakai tarif efektif rata-rata (TER A, B, dan C) menurut status keluarga. Bulan Desember, atau bulan terakhir karyawan, dihitung ulang setahun dengan tarif Pasal 17. Karyawan tanpa NPWP belum diperlakukan khusus, jadi periksa secara manual. Tarif dan batas upah BPJS berupa parameter dengan tanggal berlaku.

## e-Faktur

**Lokalisasi Indonesia > e-Faktur** membuat berkas XML dari faktur penjualan terposting dalam satu periode untuk diimpor ke Coretax. Berkasnya mengikuti struktur yang dipublikasikan, tetapi belum divalidasi terhadap skema resmi dan belum pernah diimpor ke Coretax. Cobalah dulu dengan beberapa faktur.

## Laporan keuangan

Laba rugi, neraca, arus kas, perubahan ekuitas, neraca saldo, buku besar, umur piutang dan utang, serta rekonsiliasi fiskal. Catat koreksi untuk SPT sebagai jurnal di buku **Fiskal**: rekonsiliasi menampilkan angka komersial, koreksi, dan fiskal berdampingan, sedangkan laporan komersial tidak berubah. Neraca saldo konsolidasi menjumlahkan beberapa perusahaan; transaksi antarperusahaan harus dieliminasi dengan jurnal.

## Menutup bulan

1. Posting atau batalkan dokumen yang masih terbuka.
2. Rekonsiliasi rekening koran.
3. Jalankan penyusutan dan penggajian.
4. Pastikan nilai persediaan sama dengan akun 1310, dan laporan umur sama dengan 1210 dan 2110.
5. Tutup periodenya.
