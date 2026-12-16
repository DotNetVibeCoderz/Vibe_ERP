# Panduan pengguna

## Mengenal layar

- Menu hanya menampilkan yang boleh dibuka peran Anda. Tekan **Ctrl+K** untuk langsung menuju menu, dokumen, pelanggan, atau barang.
- Nama perusahaan di kiri atas dipakai untuk berpindah perusahaan. Angka, dokumen, dan stok selalu milik satu perusahaan.
- Ikon di kanan atas: persetujuan yang menunggu Anda, notifikasi, mode gelap, dan bahasa.

## Dokumen

![Pesanan penjualan](../images/document-id.png)

Pesanan, faktur, pembayaran, transfer stok, dan penggajian bekerja dengan cara yang sama. Jejak di samping nomor menunjukkan posisi dokumen.

| Status | Arti | Yang bisa dilakukan |
| --- | --- | --- |
| Draf | Sedang disusun | Ubah, ajukan, batalkan |
| Diajukan | Menunggu persetujuan | Setujui atau tolak, bila giliran Anda |
| Disetujui | Siap diberlakukan | Posting |
| Diposting | Jurnal dan stok sudah tercatat | Buat dokumen berikutnya, batalkan |
| Dibatalkan | Tidak dihitung lagi | Hanya dibaca |

- Anda tidak bisa menyetujui dokumen buatan sendiri, kecuali administrator mengizinkannya.
- Membatalkan dokumen yang sudah diposting akan mencatat pembalikan. Dokumen aslinya tetap terlihat. Pembatalan ditolak bila ada dokumen lanjutan yang bergantung padanya, misalnya pembayaran.
- Panel di kanan berisi **Diskusi**, **Berkas**, dan **Riwayat**.
- Ikon printer membuka halaman yang bisa dicetak atau disimpan sebagai PDF.

Dokumen yang berurutan dibuat dengan satu tombol, lengkap dengan jumlah yang belum terpenuhi:

- Penawaran → Pesanan penjualan → Pengiriman → Faktur penjualan → Pembayaran
- Permintaan pembelian atau permintaan penawaran → Pesanan pembelian → Penerimaan barang → Faktur pembelian → Pembayaran

Untuk barang yang kembali, buka pengirimannya dan pilih **Retur penjualan**, lalu **Nota kredit** pada retur itu. Untuk potongan harga tanpa barang, pilih **Nota kredit** pada faktur. Pembelian bekerja sama dengan **Retur pembelian** dan **Nota debit**. Tidak ada yang bisa diretur atau dikreditkan dua kali.

Faktur pembelian dicocokkan dengan pesanan dan penerimaannya. Jumlah yang melebihi penerimaan, atau harga di luar toleransi, akan ditolak.

## Daftar

Semua daftar, baik data master maupun dokumen, bekerja dengan cara yang sama.

- **Urutkan**: klik judul kolom, klik lagi untuk membalik urutan.
- **Filter**: pilih **Filter kolom** untuk menampilkan isian di bawah setiap judul. Teks mencari sebagian kata; `=Bandung` mencari yang persis sama, dan `=` saja mencari yang kosong. Angka menerima `>100`, `<=50`, dan `10..50`. Tanggal punya isian dari dan sampai. Untuk pelanggan atau barang, ketik sebagian kode atau namanya.
- **Kelompokkan**: pilih kolom di **Kelompokkan menurut**. Setiap nilai tampil bersama jumlah catatannya; klik untuk membukanya. Tanggal dikelompokkan per bulan.
- **Halaman**: pilih 25 sampai 250 baris per halaman, atau **Gulir terus** yang memuat baris sambil digulir. Pilihan ini diingat.

**Ekspor** memakai pencarian, filter, dan urutan yang sama.

## Impor dan ekspor

![Daftar barang](../images/list-id.png)

Setiap daftar data master punya tombol **Ekspor** dan **Impor** (perlu izin).

1. Pilih **Impor** lalu unduh templatnya. Templat memuat kolom, isian wajib, dan nilai yang diperbolehkan.
2. Isi templatnya. `Kode` adalah penanda catatan: kode yang sudah ada akan diperbarui, kode baru akan dibuat. Kolom yang tidak Anda sertakan tidak berubah.
3. Pilih berkas `.xlsx` atau `.csv`. Berkas diperiksa dulu tanpa disimpan, dan Anda melihat berapa catatan yang baru dan yang diperbarui.
4. Pilih **Impor baris**. Semua baris tersimpan atau tidak sama sekali. Pesan galat menyebutkan baris dan apa yang harus diperbaiki.

Berkas CSV boleh memakai koma atau titik koma, dan dibaca sebagai UTF-8.

## Dasbor dan laporan

- Dasbor bisa diekspor ke **PDF** atau **Excel** untuk periode yang sedang tampil. Ikon tabel kecil pada grafik menampilkan angkanya.
- Laporan standar mencakup laba rugi, neraca, arus kas, perubahan ekuitas, neraca saldo, buku besar, umur piutang dan utang, rekonsiliasi fiskal, anggaran terhadap realisasi, nilai persediaan, kartu stok, dan barang yang perlu dipesan. Semuanya bisa diekspor ke PDF, Excel, dan CSV.
- **Perancang laporan** membuat laporan sendiri: pilih sumber data, kolom, filter, kelompok, dan rumus, lihat pratinjaunya, lalu simpan.
- **Perancang dasbor** menyusun laporan-laporan itu menjadi dasbor Anda sendiri.

Laporan hanya menampilkan data yang boleh Anda lihat. Laporan yang dibagikan tidak memberi akses tambahan kepada siapa pun.

![Neraca](../images/report-id.png)

## Kasir (POS)

![Kasir](../images/pos-id.png)

Pindai barcode atau ketik nama, atur jumlah, lalu terima pembayaran. Satu langkah ini membuat pengiriman, faktur, dan penerimaan kasnya. Kasir memerlukan koneksi; penjualan luring belum didukung.

## Asisten

![Asisten](../images/assistant-id.png)

Tersedia bila administrator sudah mengatur modelnya. Bertanyalah dengan bahasa sehari-hari. Asisten membaca data dengan izin yang sama seperti Anda, menyebutkan sumbernya, dan tidak pernah mengubah data sendiri. Asisten bisa mengusulkan draf, yang baru tersimpan setelah Anda konfirmasi.

## Pintasan

| Tombol | Fungsi |
| --- | --- |
| Ctrl+K | Cari menu dan data |
| Tab, Shift+Tab | Isian berikutnya dan sebelumnya |
| Esc | Tutup dialog |
