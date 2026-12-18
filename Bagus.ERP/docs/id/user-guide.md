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
- Ikon printer membuka halaman untuk dicetak, dan **Unduh PDF** memberi berkas dengan tata letak standar. Dengan [templat cetak](#templat-cetak) Anda menentukan tampilannya.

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

- **Kalender**: pilih **Kalender menurut …** untuk melihat catatan pada hari-hari sebuah kolom tanggal. Filter tetap berlaku.
- **Tampilan**: pilih **Tampilan > Simpan tampilan ini** untuk menyimpan pencarian, filter, urutan, pengelompokan, dan kalender dengan sebuah nama. Tampilan bisa terbuka sendiri saat Anda membuka daftar itu. Dengan izin `platform.views.share` Anda bisa menyimpannya untuk semua orang.

**Ekspor** memakai pencarian, filter, dan urutan yang sama.

## Impor dan ekspor

![Daftar barang](../images/list-id.png)

Setiap daftar data master punya tombol **Ekspor** dan **Impor** (perlu izin).

1. Pilih **Impor** lalu unduh templatnya. Templat memuat kolom, isian wajib, dan nilai yang diperbolehkan.
2. Isi templatnya. `Kode` adalah penanda catatan: kode yang sudah ada akan diperbarui, kode baru akan dibuat. Kolom yang tidak Anda sertakan tidak berubah.
3. Pilih berkas `.xlsx` atau `.csv`. Berkas diperiksa dulu tanpa disimpan, dan Anda melihat berapa catatan yang baru dan yang diperbarui.
4. Pilih **Impor baris**. Semua baris tersimpan atau tidak sama sekali. Pesan galat menyebutkan baris dan apa yang harus diperbaiki.

Berkas CSV boleh memakai koma atau titik koma, dan dibaca sebagai UTF-8.

## Nomor seri dan biaya tambahan

- Nyalakan **Nomor seri** pada barang, maka setiap penerimaan, pengiriman, transfer, dan retur meminta satu nomor per unit. Pisahkan dengan koma atau baris baru, atau tulis rentang: `SN001..SN020`. **Persediaan > Nomor seri** menampilkan lokasi setiap unit.
- Ongkos angkut, bea masuk, dan asuransi: buat **Biaya perolehan** lalu pilih penerimaan barangnya. Biaya dibagi menurut nilai atau jumlah dan menambah nilai persediaan. Bagian untuk barang yang sudah terjual masuk ke harga pokok penjualan.

## Jadwal produksi

**Produksi > Jadwal produksi** menyusun perintah kerja terbuka menurut jam yang dimiliki tiap pusat kerja, yang paling mendesak dulu. **Simpan tanggal ini** menulis tanggal rencana ke perintah kerja. Akhir pekan dilewati; hari libur nasional belum.

## Komisi penjualan

1. Di **Tenaga penjual**, isi persentase dan kapan komisi diperoleh: saat faktur diposting atau saat lunas. Dengan nama pengguna, dokumen baru dari pengguna itu otomatis mendapat tenaga penjualnya. Dengan mitra, komisi menjadi tagihan yang bisa dibayar.
2. Buat dokumen **Komisi penjualan**. Isinya semua faktur yang belum mendapat komisi. Tarif per baris boleh diubah; baris yang dihapus akan muncul lagi, jadi isi 0% bila tidak dibayar.
3. Posting. Nota kredit yang dibuat kemudian menarik bagiannya pada perhitungan berikutnya.

## Templat cetak

**Administrasi > Templat cetak** menyimpan tata letak Anda sendiri, berupa HTML dengan penanda seperti `{{ doc.docNo }}`. Pilih jenis dokumen untuk mulai dari contoh yang sudah jadi, dan lihat hasilnya dengan dokumen asli di sebelahnya. `{{ words raw.total }}` menulis jumlah sebagai terbilang. Satu templat per jenis bisa menjadi standar. Templat tidak bisa menjalankan skrip atau memuat apa pun dari luar; masukkan logo sebagai alamat `data:`.

## Menjual lebih banyak

- **Termin pembayaran** membagi faktur menjadi cicilan, misalnya 30% sekarang dan 70% setelah 60 hari. Berikan pada pelanggan atau pemasok, atau pilih di dokumen. Setiap cicilan punya jatuh tempo sendiri di laporan umur. Nota kredit mengurangi cicilan terakhir lebih dulu.
- **Promosi** memberi diskon untuk satu barang, satu kategori, atau semua, selama periode tertentu dan mulai jumlah minimum. Diskon yang diketik manual tetap dipakai. Dengan kode kupon, promosi hanya berlaku untuk dokumen yang memuat kode itu; **Batas pemakaian** membatasi jumlah faktur yang boleh memakainya.
- **Kontrak penjualan** menyepakati harga dan jumlah untuk suatu periode. **Pesan dari kontrak** membuat pesanan dengan harga kontrak; pesanan tidak bisa melebihi sisa kontrak.
- **Paket**: barang berjenis *Paket* memuat daftar komponen. Saat dikirim, komponenlah yang keluar dari stok; retur mengembalikannya.
- **Wilayah** mengelompokkan pelanggan dan bisa menunjuk tenaga penjual, yang lalu terisi pada dokumen pelanggan itu. **Target penjualan** menetapkan penjualan bersih per tenaga penjual atau wilayah untuk suatu periode; laporan *Penjualan terhadap target* menunjukkan capaiannya.
- **Dokumen berulang**: pada dokumen apa pun pilih **Ulangi** untuk membuat salinan setiap beberapa hari, minggu, bulan, atau tahun, sampai tanggal tertentu. Faktur bulanan dengan tanggal akhir adalah langganan. Bila salinan gagal dibuat, jadwalnya berhenti dan pemiliknya diberi tahu alasannya.
- **Permintaan pembayaran** mengirim tautan bayar faktur ke pelanggan. Tautan menampilkan jumlah dan cara transfer. Layanan pembayaran bisa mengonfirmasi pembayaran, yang langsung dibukukan sebagai penerimaan (lihat konfigurasi).

## Sif kasir

Kasir membuka sif dengan uang di laci. Penjualan di kasir dihitung untuk sif terbuka milik kasir dan akun kas itu. Di akhir, isi uang yang dihitung lalu posting sifnya: selisihnya masuk ke akun 6250. Atur parameter `sales.pos.require-shift` ke `true` untuk menolak penjualan tanpa sif terbuka.

## Biaya karyawan

**Uang muka karyawan** memberi uang untuk biaya yang akan datang. **Klaim biaya** memuat apa yang dibelanjakan, dengan bukti sebagai berkas; klaim memakai uang muka lebih dulu, dan sisanya dibayar dari akun yang Anda pilih atau dicatat sebagai utang kepada karyawan (2350). Biayanya masuk ke pusat biaya karyawan, kecuali baris menyebut pusat biaya lain.

## Stok dan gudang

- **Batch** dengan tanggal kedaluwarsa: isi di penerimaan barang. Pengiriman tanpa batch mengambil batch yang paling cepat kedaluwarsa, dan tidak pernah batch yang sudah kedaluwarsa. **Persediaan > Batch** menampilkannya.
- **Satuan**: di *Satuan barang*, beri barang satuan lain, misalnya dus isi 24. Dokumen lalu bisa memakai satuan itu; harga dan jumlah di baris dalam satuan tersebut, sedangkan stok dihitung dalam satuan dasar.
- **Varian**: pada barang, **Buat varian** dengan satu atribut per baris, misalnya `Ukuran: S, M, L`. Setiap kombinasi yang belum ada menjadi barang dengan harga barang aslinya.
- **Reservasi**: bila parameter `sales.reserve-stock` bernilai `true`, pesanan penjualan yang diposting menyisihkan stoknya. Pengiriman lain tidak bisa mengambilnya; pengiriman pesanan itu sendiri memakainya. *Stok bebas untuk dijanjikan* menampilkan sisanya.
- *Daftar ambil* memuat apa yang diambil untuk pengiriman yang belum diposting, dan *Daftar penyimpanan* ke mana barang yang diterima disimpan, keduanya menurut urutan jalan melewati rak.
- Pengiriman punya **kurir**, nomor resi, jumlah koli, dan berat.
- **Layar barcode** (Persediaan > Layar barcode): hitung stok di ponsel atau dengan pemindai, termasuk barcode dus dari satuan barang, lalu simpan sebagai draf stock opname.
- **Dropship**: pada pesanan penjualan yang diposting, *Dropship dari pemasok* membuat pesanan pembelian; *Pemasok sudah mengirim* pada pesanan itu memposting pengiriman tanpa stok; fakturnya menjadi harga pokok penjualan.
- **Subkontrak**: perintah kerja dengan subkontraktor mengambil bahan dari gudang di lokasinya; ongkosnya menjadi tagihan mereka.
- **Lantai produksi**: operasi perintah kerja yang dirilis per pusat kerja, dimulai, dijeda, dan diselesaikan dengan jam kerjanya. **Perubahan rekayasa** mengganti bahan daftar bahan dan menyimpan revisi lama. **Jadwal induk produksi** menambah jumlah rencana yang dihitung MRP.

## Produksi dan pemeliharaan

- Baris daftar bahan bisa berupa **produk samping**, misalnya serbuk kayu, yang keluar dari produksi dan mendapat bagian biaya. **Bongkar** pada perintah kerja mengurai barang jadi menjadi bahannya.
- **Peralatan** dengan interval mendapat draf perintah pemeliharaan pencegahan tiga hari sebelum jatuh tempo. Memposting perintah mengeluarkan suku cadang dan memajukan tanggal berikutnya. Jam berhenti dicatat di perintah itu.
- Inspeksi mutu yang gagal membuka **ketidaksesuaian**. Ketidaksesuaian hanya bisa ditutup bila penyebab dan pencegahannya sudah ditulis.
- *Perbandingan penawaran* menjajarkan penawaran dari satu permintaan pembelian dan menandai yang termurah; evaluasi pemasok menampilkan retur dan harga di atas pesanan.

## Karyawan

- **Komponen gaji** menambah tunjangan atau potongan per karyawan dan periode; pendapatan bisa kena pajak atau tidak. **Pinjaman karyawan** dibayarkan dari kas dan dipotong dari gaji tiap bulan sampai lunas.
- **Dengan THR** pada penggajian membayar THR bersama bulan itu: satu bulan upah setelah dua belas bulan masa kerja, seperdua belas untuk setiap bulan penuh sebelumnya. THR dipajaki bersama bulan itu.
- **Sif** dan penugasannya mencatat jam kerja. Dengan parameter `hr.overtime-needs-approval`, penggajian hanya membayar lembur yang tercakup **pengajuan lembur** yang disetujui. `hr.leave-carry-over-days` membawa sisa cuti ke tahun berikutnya.
- **Rekrutmen**: lowongan dan pelamar per tahap; **Rekrut** menjadikan pelamar karyawan dengan gaji lowongan dan memulai daftar periksa orientasi. Daftar periksa **orientasi dan keluar** hanya bisa diposting bila semua tugas selesai; keluar mengisi hari terakhir.
- **Penilaian kinerja** menilai sasaran berbobot; **pelatihan** memberi keahliannya kepada yang lulus.
- **Halaman saya** menampilkan cuti, slip gaji, dan pengajuan karyawan, dan bisa dipakai mengajukan cuti dan lembur. Isi nama pengguna pada data karyawan dan beri peran izin `hr.self.use`.

## Layanan

- **Tingkat layanan** menetapkan, per prioritas dan bisa per pelanggan, dalam berapa jam tiket dijawab dan diselesaikan. Tiket menampilkan tenggatnya dan apakah terlambat; *Tingkat layanan yang dicapai* merangkumnya. Jam dihitung jam kalender.
- **Janji temu** satu orang tidak boleh bertabrakan. **Kunjungan servis** mencatat pekerjaan di tempat pelanggan dan bisa menutup tiket. *Jam terencana per orang* menampilkan dua minggu ke depan.
- Barang dengan **Garansi (bulan)** mendapat garansi per nomor seri saat dikirim.
- **Kendaraan** mengumpulkan biayanya (BBM, servis, tol), dibayar dari kas; *Biaya kendaraan* menampilkan biaya per kilometer.
- **Penyewaan** meminjamkan barang dengan tarif harian, sejauh gudang masih punya yang bebas; **Terima kembali dan fakturkan** membuat draf faktur sesuai hari pemakaian.
- **Tanda tangan**: pada dokumen apa pun, **Minta tanda tangan** memberi tautan. Penanda tangan melihat dokumen, menggambar tanda tangan, lalu menandatangani; hash dokumen disimpan, dan tautan untuk dokumen yang berubah sesudahnya menolak ditandatangani. Ini tanda tangan elektronik, bukan tanda tangan tersertifikasi (PSrE).

## Ke luar perusahaan

- **Portal**: beri pelanggan atau pemasok pengguna dengan peran *Portal pelanggan* lalu pilih mitranya di *Portal untuk mitra* (Pengguna dan peran). Mereka melihat faktur, pesanan, dan tiket mereka, mengunduh masing-masing sebagai PDF, membayar faktur terbuka lewat tautan, dan membuka tiket. Pemasok melihat pesanan pembelian mereka dan mengonfirmasi tanggal kirim. Selain itu mereka tidak melihat apa-apa; demo punya pengguna `pelanggan`.
- **Toko daring**: barang yang ditandai *Di toko daring* ditawarkan di portal dengan harga jualnya. Pesanan masuk sebagai pesanan penjualan yang diajukan, dihitung harga dan pajaknya seperti pesanan lain.
- **Kampanye email** dikirim ke mitra yang *menerima buletin*, bisa hanya pelanggan atau satu kota. Posting akan mengirimnya, paling banyak 5.000 sekaligus. Setiap email diakhiri tautan untuk berhenti berlangganan.
- **Survei** punya pertanyaan nilai, pilihan, dan teks. Setelah disimpan, survei mendapat tautan yang bisa dijawab siapa saja tanpa masuk; *Hasil survei* menampilkan jawaban per pertanyaan.
- **WhatsApp**: buat koneksi dengan kode `whatsapp`, alamat `https://graph.facebook.com/v21.0/`, dan token akses sebagai *Bearer*, lalu isi parameter `crm.whatsapp-phone-id` dengan id nomor pengirim. Fungsi *Kirim pesan WhatsApp* lalu bisa dipakai di alur kerja dan lewat API. WhatsApp hanya mengantar teks bebas dalam 24 jam sejak pesan terakhir pelanggan.
- **Dokumen** menyimpan kontrak, sertifikat, dan prosedur dengan folder, tag, mitra, dan masa berlaku; berkasnya adalah lampiran data itu, yang terbaru di atas.
- **Basis pengetahuan** (Administrasi): artikel dengan tanda sederhana (`#` judul, `-` daftar, `**tebal**`). Artikel yang terbit bisa dicari staf; artikel untuk pelanggan ditujukan bagi portal.

## Dokumen dan AI

- **Tanya dokumen** (Kecerdasan buatan) menjawab pertanyaan dari artikel yang terbit dan dari berkas PDF serta teks dokumen yang disimpan. Bagian yang dipakai disebutkan; jawaban hanya berasal dari data yang boleh Anda baca. Bila model belum diatur, halaman memberitahukannya.
- **Baca faktur** membaca faktur pemasok (PDF berisi teks, atau foto) menjadi draf faktur pembelian. Pemasok dicari menurut NPWP atau nama, barang menurut kode atau nama. Periksa peringatannya, pilih yang tidak ditemukan, lalu **Buat draf**. Harga yang ditulis cara Indonesia (18.500) dibaca dengan benar.

## Masuk dengan passkey

Di **Pengaturan > Passkey**, tambahkan passkey: ponsel, laptop, atau kunci keamanan meminta sidik jari, wajah, atau PIN. Sesudahnya **Masuk dengan passkey** di halaman login tidak butuh kata sandi. Passkey dihitung sebagai dua faktor. Hapus passkey di sana bila perangkat hilang.

## Gudang 3D dan desktop

- Di **Gudang 3D**, tombol panah menelusuri lorong setinggi mata. Di browser dengan headset VR, **Masuk VR** menampilkan gudang di sekitar Anda; pelatuk berpindah ke lorong berikutnya.
- **Bagus ERP Desktop** (Windows, macOS, Linux, dari rilis) masuk ke server dan menampilkan rak dalam 3D dengan stok terkini. Klik lokasi rak atau barisnya untuk melihat barangnya. Untuk layar di gudang, aplikasi bisa masuk sendiri (`BAGUS_URL`, `BAGUS_USER`, `BAGUS_PASSWORD`).

## Dasbor dan laporan

- Dasbor bisa diekspor ke **PDF** atau **Excel** untuk periode yang sedang tampil. Ikon tabel kecil pada grafik menampilkan angkanya.
- Laporan standar mencakup laba rugi, neraca, arus kas, perubahan ekuitas, neraca saldo, buku besar, umur piutang dan utang, rekonsiliasi fiskal, anggaran terhadap realisasi, nilai persediaan, kartu stok, dan barang yang perlu dipesan. Semuanya bisa diekspor ke PDF, Excel, dan CSV.
- **Perancang laporan** membuat laporan sendiri: pilih sumber data, kolom, filter, kelompok, dan rumus, lihat pratinjaunya, lalu simpan.
- **Perancang dasbor** menyusun laporan-laporan itu menjadi dasbor Anda sendiri.

Laporan hanya menampilkan data yang boleh Anda lihat. Laporan yang dibagikan tidak memberi akses tambahan kepada siapa pun.

![Neraca](../images/report-id.png)

## Kasir (POS)

![Kasir](../images/pos-id.png)

Pindai barcode atau ketik nama, atur jumlah, lalu terima pembayaran. Satu langkah ini membuat pengiriman, faktur, dan penerimaan kasnya.

### Kasir yang bisa luring

![Kasir luring](../images/till-id.png)

**Kasir > Kasir yang bisa luring** membuka halaman terpisah untuk toko dengan koneksi yang sering putus. Buka sekali saat tersambung; setelah itu halaman bisa dibuka, menjual, dan mencetak tanpa koneksi.

- Penjualan luring disimpan di perangkat dan dikirim saat koneksi kembali. **Menunggu dikirim** menampilkan jumlahnya. Setiap penjualan dibukukan sekali, pada tanggalnya sendiri dan dengan harga yang dibayar pelanggan.
- Server bisa menolak penjualan, misalnya karena stok habis. Penjualan itu tetap di daftar beserta alasannya: perbaiki penyebabnya lalu pilih **Coba lagi**.
- Jangan menghapus data browser selama masih ada yang menunggu, karena penjualan itu hanya ada di sana. Penjualan yang lebih tua dari 31 hari ditolak.
- Perlu https (atau localhost), dan mata uang tanpa sen seperti rupiah.

## Asisten

![Asisten](../images/assistant-id.png)

Tersedia bila administrator sudah mengatur modelnya. Bertanyalah dengan bahasa sehari-hari. Asisten membaca data dengan izin yang sama seperti Anda, menyebutkan sumbernya, dan tidak pernah mengubah data sendiri. Asisten bisa mengusulkan draf, yang baru tersimpan setelah Anda konfirmasi.

- **Percakapan** tersimpan di sebelah kiri, terbaru di atas, dan hanya bisa dilihat oleh Anda. **Percakapan baru** memulai yang lain, ikon tempat sampah menghapusnya, dan **Bersihkan** membuang pesan dan berkas percakapan yang sedang dibuka tanpa menghapus percakapannya.
- **Model**: bila tersedia beberapa model, pilih satu untuk setiap percakapan. Model bertanda *hanya teks* tidak bisa membaca gambar.
- **Berkas**: tombol klip melampirkan gambar dan dokumen (PDF, Word, Excel, PowerPoint, CSV, dan lainnya), sampai 10 sekaligus. Tanyakan foto nota, kontrak, atau daftar harga; pertanyaan berikutnya di percakapan yang sama tetap bisa memakainya.
- **Contoh** di percakapan kosong menunjukkan apa yang bisa ditanyakan; sekali klik akan memasukkan pertanyaannya ke kotak.
- Jawaban menampilkan tabel, kode, gambar, pemutar video dan audio, serta tautan. **Salin** menyalin jawaban sebagai teks, dan setiap blok kode punya tombol salin sendiri.
- **Enter** mengirim; **Shift+Enter** membuat baris baru.

## Pintasan

| Tombol | Fungsi |
| --- | --- |
| Ctrl+K | Cari menu dan data |
| Tab, Shift+Tab | Isian berikutnya dan sebelumnya |
| Esc | Tutup dialog |
