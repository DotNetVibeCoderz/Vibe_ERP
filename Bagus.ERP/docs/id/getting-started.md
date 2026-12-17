# Mulai cepat

## Menjalankan demo

Pasang .NET 10 SDK, lalu:

```bash
dotnet run --project src/Host/BagusErp.Web --launch-profile demo
```

Saat pertama dijalankan, program membuat basis data SQLite berisi data contoh di `src/Host/BagusErp.Web/App_Data`. Ini butuh beberapa detik. Buka <http://localhost:5080>. Daftar pengguna demo ada di [README](https://github.com/DotNetVibeCoderz/Vibe_ERP/blob/main/Bagus.ERP/README.id.md#coba-dari-kode-sumber). Untuk mengulang dari awal, hentikan program lalu hapus folder `App_Data`.

## Tur lima menit

1. Masuk sebagai `sales`. Buka **Penjualan > Pesanan penjualan > Baru**, pilih pelanggan, tambahkan barang, lalu simpan. Dokumen berstatus draf.
2. Pilih **Ajukan**. Pesanan kecil langsung disetujui; yang lebih besar menunggu manajer.
3. Masuk sebagai `gudang` dan buka pesanan tadi. **Buat pengiriman** menghasilkan draf berisi jumlah yang belum terpenuhi. Ajukan lalu posting. Stok berkurang dan harga pokok dibukukan.
4. Masuk sebagai `akuntan`, buka pengiriman, lalu buat fakturnya. Posting faktur itu. Piutang, pendapatan, dan PPN dibukukan.
5. Buka tab **Riwayat** pada faktur untuk melihat siapa melakukan apa.

## Memulai dengan perusahaan sendiri

Gunakan PostgreSQL atau SQL Server dan matikan mode demo:

```bash
export ASPNETCORE_ENVIRONMENT=Production
export Database__Provider=PostgreSql
export ConnectionStrings__Default="Host=localhost;Database=bagus;Username=bagus;Password=..."
export Setup__CompanyName="PT Maju Bersama"
export Setup__AdminPassword="kata sandi awal yang panjang"
dotnet run --project src/Host/BagusErp.Web --no-launch-profile
```

Saat pertama dijalankan, program membuat tabel, bagan akun Indonesia, aturan pajak, peran standar, dan pengguna `admin`. Tanpa `Setup__AdminPassword`, kata sandi acak ditulis sekali ke log.

Di mode produksi, cookie masuk hanya bekerja lewat HTTPS. Pasang reverse proxy di depannya, seperti dijelaskan di [Deployment](deployment.md).

Langkah berikutnya, secara berurutan:

1. Ganti kata sandi administrator di **Pengaturan**, di menu di bawah nama Anda.
2. Lengkapi nama, alamat, dan NPWP di **Administrasi > Perusahaan**.
3. Minta akuntan memeriksa bagan akun, dan konsultan pajak memeriksa aturan pajak.
4. Impor mitra, barang, dan gudang dari Excel ([caranya](user-guide.md#impor-dan-ekspor)).
5. Masukkan saldo awal sebagai jurnal dan stok awal sebagai stok opname.
6. Buat pengguna dan beri masing-masing peran sekecil yang mencukupi ([Administrasi](administration.md)).
