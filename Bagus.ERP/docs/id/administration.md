# Administrasi

## Pengguna, peran, dan klien API

Buka **Administrasi > Pengguna dan peran**.

- **Peran** adalah kumpulan izin. Penamaannya `{modul}.{catatan}.{tindakan}`, misalnya `sales.sales-orders.approve`. Tanda `*` mewakili sisanya, jadi `sales.*` mencakup seluruh penjualan.
- Peran juga bisa punya **batas persetujuan**, yaitu nilai terbesar yang boleh disetujui anggotanya.
- **Pengguna** memiliki satu atau beberapa peran, serta perusahaan dan (opsional) cabang tempat ia boleh bekerja.
- **Klien API** dipakai sistem lain. Rahasianya hanya ditampilkan sekali. Beri peran yang berisi izin seperlunya saja.

Anda hanya bisa memberikan hak yang Anda miliki sendiri. Akun dikunci sementara setelah beberapa kali salah kata sandi. Perubahan hak berlaku dalam hitungan detik.

Peran standar: Administrator, Direktur, Manajer Keuangan, Akuntan, Manajer Penjualan, Penjualan, Pembelian, Gudang, Produksi, Manajer SDM, Kasir, dan Auditor.

## Faktor kedua (verifikasi dua langkah)

Setiap orang mengaktifkannya di **Pengaturan > Faktor kedua**, pada menu di bawah namanya: pindai kode dengan aplikasi autentikator, masukkan satu kode, lalu simpan kode pemulihan di tempat aman. Setiap kode pemulihan hanya berlaku sekali. `Security:RequireMfa` mewajibkannya untuk semua orang. Bila seseorang kehilangan ponsel dan kodenya, atur ulang lewat **Pengguna dan peran**; tindakan ini tercatat di jejak audit.

## Laporan terjadwal

**Administrasi > Laporan terjadwal** mengirim laporan lewat email setiap hari, minggu, atau bulan. Laporan dijalankan dengan hak pembuat jadwal, jadi berhenti bila orang itu kehilangan akses. Untuk langsung mencobanya, panggil `POST /api/v1/report-schedules/{id}/run`. Email harus [dikonfigurasi](configuration.md#email) dulu.

## Aturan persetujuan

**Administrasi > Aturan persetujuan** menentukan siapa menyetujui apa. Satu aturan berisi jenis dokumen, nilai minimum, tingkat, dan peran. Dokumen melewati tingkat secara berurutan. Bila tidak ada aturan yang cocok, dokumen langsung disetujui saat diajukan. Secara bawaan, pembuat dokumen tidak boleh menyetujui dokumennya sendiri.

![Persetujuan](../images/approvals-id.png)

## Parameter bisnis

**Pengaturan > Aturan bisnis**, di menu di bawah nama Anda, memuat nilai seperti toleransi harga pembelian dan tarif BPJS. Setiap nilai punya tanggal mulai berlaku. Transaksi lama tetap memakai nilai pada tanggalnya, jadi jangan menimpa nilai lama untuk mengubah aturan hari ini.

## Menambah kolom dan jenis catatan

- **Perancang entitas** menambah kolom pada catatan yang ada, dan membuat jenis catatan baru lengkap dengan daftar, formulir, API, aturan validasi, dan rumus.
- Rumus bisa membaca kolom pada catatannya dan memanggil beberapa fungsi yang disediakan. Rumus tidak bisa menyentuh berkas, jaringan, atau data lain. Contoh: `to - from`, atau aturan seperti `qty * price > 1000000`.

## Menutup periode

**Keuangan > Tutup buku** menutup satu bulan. Periode tertutup menolak semua posting dari kanal mana pun. Jalankan penyusutan lebih dulu. Periode bisa dibuka kembali oleh yang berizin, dan tindakan itu tercatat.

## Jejak audit

Setiap perubahan dicatat: siapa, kapan, nilai lama, dan nilai baru. Entri saling terikat dengan hash, sehingga **Periksa keutuhan** di **Administrasi > Jejak audit** dapat menemukan entri yang diubah atau dihapus. Verifikasi menemukan perubahan, tetapi tidak mencegah orang yang punya akses penuh ke basis data menulis ulang seluruh rantai. Untuk itu, salin hash terakhir secara berkala ke tempat di luar basis data.

## Webhook

**Administrasi > Webhook** mengirim event ke sistem lain. Pola event berupa nama seperti `sales-invoices.posted`, atau awalan seperti `sales-*`. Pengiriman yang gagal diulang dengan jeda yang makin panjang, total delapan kali, lalu disisihkan. Cara memeriksa tanda tangannya ada di [API dan SDK](api-and-sdks.md#webhook).

## Bahasa dan tampilan

Layar tersedia dalam bahasa Indonesia dan Inggris. Warna perusahaan, bentuk sudut, dan kepadatan diatur di **Pengaturan**. Plugin atau catatan terjemahan bisa mengganti teks apa pun.
