# Alur kerja

Alur kerja menjalankan langkah dengan sendirinya: setelah suatu event, sesuai jadwal, saat dimulai seseorang, atau saat sistem lain memanggil alamatnya. Alur kerja dapat meminta orang, menunggu berhari-hari, memanggil layanan web, dan mengerjakan daftar. Alur kerja digambar di kanvas, di peramban pada **Administrasi → Alur kerja**, dengan `bagus workflow design`, atau di Bagus App Generator.

Alur kerja bertindak dengan hak orang yang terakhir menerbitkannya, sesuai keadaan saat ini. Bila orang itu keluar atau kehilangan hak, alur kerja berhenti pada langkah yang memerlukan hak tersebut.

## Mulai dari alur kerja siap pakai

**Alur kerja** menampilkan enam alur siap pakai: permintaan pembelian dengan dua persetujuan, pengingat pembayaran terlambat, melengkapi pelanggan baru, serah terima pekerjaan sebelum cuti, memesan barang yang menipis, dan pesanan dari toko web. Membukanya membuat salinan yang belum disimpan; tidak ada yang berjalan sebelum diterbitkan.

## Kanvas

- Seret langkah dari palet ke kanvas, atau klik **+** di bawah sebuah langkah. Seret dari port ke langkah lain untuk menyambungkan; klik garis untuk menghapusnya di panel kanan.
- Ctrl+Z dan Ctrl+Y mengurungkan dan mengulangi, Ctrl+C dan Ctrl+V menyalin langkah, **Rapikan** menata ulang semuanya. Roda tetikus menggulir, dengan Ctrl memperbesar dan memperkecil; `0` menampilkan semuanya.
- Masalah ditampilkan saat menggambar, pada langkahnya dan di bilah alat. Alur yang masih bermasalah dapat disimpan sebagai draf, tetapi belum dapat diterbitkan.
- **Simpan** menyimpan draf. **Terbitkan** menjadikannya versi yang berjalan. Proses yang sedang berjalan tetap memakai versi saat ia dimulai.

## Langkah

| Kelompok | Langkah | Fungsinya |
| --- | --- | --- |
| Alur | Jika | Dua jalan keluar, *ya* dan *tidak*, menurut syarat seperti `total > 10000000` |
| | Pilih jalur | Satu jalan keluar per nilai, ditambah *selain itu* |
| | Bersamaan, Satukan | Beberapa cabang sekaligus; *Satukan* menunggu semua cabang yang sedang berjalan |
| | Untuk setiap | Mengulang cabang untuk setiap baris atau data yang ditemukan, paling banyak 500 |
| | Tunggu | Selama jangka waktu (`3 days`, `4 hours`), sampai tanggal, atau sampai event, dengan jalan keluar *terlambat* |
| | Berhenti | Mengakhiri seluruh alur kerja |
| Orang | Minta seseorang | Tugas dengan pilihan dan pertanyaan opsional, untuk nama pengguna, `role:Nama`, dan `manager`, dipisah koma, atau nilai seperti `{user}`. `manager` adalah atasan, yang diatur di **Pengguna**, dari orang yang memulai proses; untuk proses yang dimulai oleh event, atasan orang yang membuat datanya. Satu atau semua orang menjawab. Pengingat, batas waktu menjawab, dan eskalasi ke orang lain |
| | Beri tahu | Pesan di ERP, dan lewat email bagi yang menginginkannya |
| | Kirim email | Ke alamat mana pun, dapat disertai PDF dokumennya atau laporan |
| Data | Cari data, Buat data, Ubah data | Sebagai pemilik alur kerja, dengan izinnya |
| | Ajukan, posting, atau batalkan | Pada dokumen. Batas persetujuan tetap berlaku: persetujuan tetap dilakukan orang |
| | Buat dokumen lanjutan, Tambah komentar, Lampirkan laporan | Misalnya faktur dari pengiriman |
| Sistem | Panggil fungsi | Logika bisnis modul atau plugin, termasuk **Tanya model AI** (`ai-ask`) |
| | Panggil layanan web | Lewat koneksi, lihat di bawah |
| | Jalankan alur kerja | Alur kerja manual lain; dapat menunggu hasilnya |
| | Terbitkan event, Tetapkan nilai | Untuk webhook dan alur kerja lain; nilai untuk langkah berikutnya |

Setiap langkah dapat diberi syarat (*Hanya jika*), jumlah pengulangan setelah galat, dan jalan keluar *bila galat*. Langkah yang hasilnya diberi nama, misalnya `balance`, membuat kolom-kolomnya tersedia bagi langkah berikutnya sebagai `{balance_receivableOverdue}`.

## Nilai

`{field}` diganti dengan nilai: kolom data yang memulai alur kerja, pertanyaan formulir awal, atau hasil langkah sebelumnya. Nilai yang diawali `=` dihitung: `=amount * 1.1`. Panel *Nilai yang dapat dipakai* menampilkan semua yang dikenal pada suatu langkah; klik kolom isian dulu, lalu nilainya.

## Uji coba dan riwayat

**Coba** menjalankan langkah seperti yang tampil di kanvas, lalu membatalkan semuanya. Tidak ada orang yang diminta, tidak ada email terkirim, dan tidak ada layanan web yang dipanggil; langkah-langkah itu memakai *Contoh hasil untuk uji coba*. Klik sebuah langkah sesudahnya untuk melihat masukan dan hasilnya.

**Riwayat** menampilkan proses terakhir. Membukanya menunjukkan jalur yang dilalui di kanvas, langkah yang sedang ditunggu, dan galat langkah yang gagal. Proses yang gagal dapat dilanjutkan dari langkah tersebut setelah penyebabnya diperbaiki; langkah yang sudah selesai tidak diulang. Tab **Alur kerja** di halaman data menampilkan proses yang menyangkut data itu.

## Tugas

Tugas terbuka setiap orang ada di **Tugas**, dengan jumlahnya di bilah atas. Tugas menampilkan penjelasan, data yang bersangkutan, dan pertanyaannya. Tugas dapat dijawab atau diserahkan kepada orang lain yang aktif di perusahaan.

## Koneksi

Administrator menambahkan layanan luar di **Administrasi → Koneksi**: alamat dasar dan cara masuk (tanpa, token, nama pengguna dan kata sandi, header, atau OAuth client credentials). Rahasia disimpan terenkripsi dan tidak pernah ditampilkan lagi. Mengubah alamat ke server lain mengharuskan rahasia dimasukkan ulang.

Alur kerja hanya dapat memanggil alamat di bawah alamat dasar koneksi. Alamat harus memakai https dan menuju server publik; `Workflows:AllowPrivateNetwork` = `true` mengizinkan http dan alamat di jaringan sendiri, untuk pengujian.

## Dimulai dari sistem lain

Alur kerja dengan pemicu **Webhook** mendapat alamat rahasia setelah diterbitkan:

```bash
curl -X POST https://erp.example.com/api/v1/hooks/<kunci> -H "Content-Type: application/json" -H "Idempotency-Key: order-1001" -d '{"number":"1001"}'
```

Isinya (paling besar 256 KB) tersedia sebagai nilai. Panggilan ulang dengan `Idempotency-Key` yang sama tidak memulai proses baru. Siapa pun yang mengetahui alamatnya dapat memulai alur kerja, jadi perlakukan seperti kata sandi; bila bocor, hapus dan buat ulang alur kerjanya.

## Alur kerja sebagai berkas

Alur kerja dapat disimpan di source control sebagai berkas `.workflow.json`:

```bash
bagus workflow design approvals/purchase.workflow.json   # gambar di peramban; menyimpan menulis berkasnya
bagus workflow push approvals/*.workflow.json            # buat atau perbarui di server
bagus workflow pull -o workflows                         # simpan alur kerja server sebagai berkas
bagus workflow try purchase-approval --data '{"amount":5000000}'
```

`bagus workflow design` membuka kanvas yang sama hanya di komputer ini, pada alamat dengan bagian acak, dan hanya meneruskan panggilan alur kerja ke ERP dengan hak Anda sendiri. Di Bagus App Generator, **Rancang alur kerja** muncul di bilah alat saat berkas `.workflow.json` dibuka.

## API

| Panggilan | |
| --- | --- |
| `GET /api/v1/workflows/catalog` | Langkah, tipe, fungsi, koneksi, dan teks untuk perancang |
| `POST /api/v1/workflows/check` | Masalah sebuah rancangan |
| `POST /api/v1/workflows/try`, `/workflows/{id}/try` | Uji coba rancangan atau alur kerja tersimpan |
| `POST /api/v1/workflows/{id}/start` | Mulai secara manual, dengan `recordId` dan `input` |
| `GET /api/v1/workflows/runs?workflowId=&recordId=`, `/runs/{id}` | Riwayat proses; `retry` dan `cancel` pada proses |
| `GET /api/v1/workflow-tasks`, `/workflow-tasks/{id}` | Tugas sendiri; `answer` dan `delegate` |
| `GET /api/v1/workflows/templates` | Alur kerja siap pakai |
