# Bagus Toolbox

Bagus Toolbox adalah aplikasi desktop untuk orang yang merawat server Bagus ERP. Toolbox memeriksa server, mencadangkan dan memulihkannya, memindahkannya ke server baru, membaca log, menemukan masalah keamanan, menanyakan arti semuanya kepada model AI, menjalankan perbaikan yang dikenal, dan menulis laporan dalam PDF dan Word. Toolbox bekerja di komputer ini dan di server mana pun yang bisa dijangkau lewat SSH, tanpa perlu memasang apa pun di server selain yang dipasang oleh [skrip instalasi](deployment.md#skrip-instalasi).

Pekerjaan yang sama bisa dilakukan di baris perintah dengan `bagus` (lihat [di bawah](#di-baris-perintah)), untuk skrip dan untuk server tanpa layar.

![Ringkasan dengan skor kesehatan dan temuan](../images/toolbox-overview-id.png)

## Pemasangan

Unduh dari [rilis terbaru](https://github.com/DotNetVibeCoderz/Vibe_ERP/releases/latest). Program membawa .NET sendiri; tidak perlu memasang yang lain.

| Sistem | Berkas | Cara |
| --- | --- | --- |
| Windows 10 dan 11 | `bagus-toolbox-<versi>-win-x64-setup.exe` | Jalankan. Terpasang untuk Anda saja tanpa hak administrator; administrator bisa memilih untuk semua pengguna. Hapus di *Settings > Apps*. Tersedia juga zip portabel. |
| Ubuntu, Debian | `bagus-toolbox_<versi>_amd64.deb` (atau `arm64`) | `sudo apt install ./bagus-toolbox_<versi>_amd64.deb`. Muncul di menu; perintahnya `bagus-toolbox`. |
| Linux lain | `bagus-toolbox-<versi>-linux-x64.tar.gz` (atau `arm64`) | Ekstrak lalu jalankan `./install.sh` (untuk Anda) atau `sudo ./install.sh --system` (untuk semua). `./install.sh --uninstall` menghapusnya. |
| macOS 12 ke atas | `bagus-toolbox-<versi>-osx-arm64.dmg` (Apple silicon) atau `osx-x64` (Intel) | Buka lalu seret *Bagus Toolbox* ke *Applications*. Aplikasi belum dinotarisasi: pertama kali, Control-klik lalu pilih *Open*. |

`bagus-toolbox --version` menampilkan versi yang terpasang.

## Server

*Komputer ini* selalu ada. Tambahkan server lain di **Server** dengan alamat, pengguna, dan kata sandi atau berkas kunci privat.

- Sambungan pertama memercayai kunci host server dan menyimpan sidik jari SHA-256-nya. Sambungan berikutnya ke server dengan kunci lain ditolak, seperti `ssh`.
- Kata sandi, passphrase kunci, dan kunci AI disimpan terenkripsi (AES-GCM) di basis data toolbox sendiri. Kunci enkripsinya dilindungi Windows (DPAPI) atau disimpan di berkas yang hanya bisa dibaca akun Anda.
- Bagus ERP yang dipasang dengan skrip instalasi ditemukan sendiri. Untuk tata letak lain, isi folder program dan berkas setelannya.
- Pekerjaan yang butuh root (menghentikan layanan, membaca setelan yang berisi kata sandi basis data) berjalan dengan `sudo -n`: pengguna harus root atau boleh memakai sudo tanpa ditanya kata sandi. Server Windows dijangkau lewat OpenSSH dengan akun administrator.

Semua yang disimpan toolbox (server, riwayat, cadangan, setelan) ada di `%APPDATA%\BagusToolbox` (Windows), `~/.config/BagusToolbox` (Linux), atau `~/Library/Application Support/BagusToolbox` (macOS). `BAGUS_TOOLBOX_HOME` memindahkannya.

## Pemeriksaan

**Periksa sekarang** membaca sistem, layanan, endpoint kesehatan, setelan, dan log, lalu memberi skor: 100 bila tidak ada temuan, berkurang 25 untuk tiap temuan kritis, 8 untuk peringatan, dan 1 untuk catatan.

| Bidang | Yang diperiksa |
| --- | --- |
| Ketersediaan | Layanan berjalan, `/health/ready` menjawab dan seberapa cepat, runtime .NET ada |
| Kapasitas | Ruang disk data, memori, beban |
| Keamanan | Mode Production, data demo, kata sandi admin pertama yang tertinggal di setelan, unggah plugin, HTTPS, port yang terbuka untuk semua, siapa yang bisa membaca berkas setelan, sertifikat, SSH yang mengizinkan root atau kata sandi, login yang ditolak dan serangan SSH di log |
| Cadangan | Belum ada cadangan dari toolbox, atau yang terakhir sudah lama |
| Pembaruan | Bagus ERP atau runtime .NET yang lebih baru (ditanyakan ke GitHub dan Microsoft; *offline* melewatinya) |
| Log | Galat fatal, banyak galat, dan lonjakan: jam dengan peringatan dan galat jauh di atas biasanya (lebih dari rata-rata ditambah tiga simpangan baku, minimal 10) |

**Log** mengelompokkan log per pesan, dengan angka, id, dan nilai dalam tanda kutip dibuang, sehingga masalah yang sama muncul sekali beserta seberapa sering terjadi. Log juga menghitung login Bagus ERP yang ditolak dan login SSH yang gagal per alamat.

![Log yang dikelompokkan per masalah](../images/toolbox-logs-id.png)

## Perbaikan

Temuan yang bisa diperbaiki toolbox punya tombol **Perbaiki**. Toolbox lebih dulu menampilkan apa yang akan dilakukan; tidak ada yang berubah sampai Anda memilih **Jalankan**.

| Perbaikan | Yang dilakukan | Risiko |
| --- | --- | --- |
| `restart-service` | Menghentikan dan menjalankan lagi layanan | Rendah |
| `tighten-settings` | Berkas setelan menjadi mode 600, sehingga akun lain tidak bisa membaca kata sandi basis data | Rendah |
| `remove-setup-password` | Membuang kata sandi admin pertama dari setelan; akun tetap memakai kata sandinya | Rendah |
| `set-production` | `ASPNETCORE_ENVIRONMENT=Production`, lalu menjalankan ulang | Sedang |
| `bind-localhost` | Hanya mendengarkan di 127.0.0.1, untuk server di belakang reverse proxy dengan HTTPS | Sedang |
| `clean-logs` | Menyimpan 14 hari terakhir jurnal sistem, log macOS, atau data build Docker | Rendah |
| `update-runtime` | Memasang runtime ASP.NET Core 10 terbaru dengan skrip Microsoft lalu menjalankan ulang | Sedang |
| `harden-ssh` | Root hanya dengan kunci, tanpa kata sandi. Hanya ditawarkan bila sambungan ini memakai kunci, agar Anda tidak terkunci di luar; `sshd -t` memeriksa konfigurasi sebelum SSH dimuat ulang | Tinggi |

![Temuan keamanan dan perbaikan yang dikenal toolbox](../images/toolbox-security-id.png)

## Tanya AI

Toolbox memakai [Microsoft.Extensions.AI](https://learn.microsoft.com/dotnet/ai/microsoft-extensions-ai) dengan layanan apa pun yang kompatibel dengan OpenAI: OpenAI, Azure OpenAI, atau model di mesin Anda sendiri (Ollama, LM Studio). Isi alamat (kosong untuk OpenAI), model, dan kuncinya.

**Analisis pemeriksaan terakhir** mengirim temuan, pembacaan, dan log yang sudah dikelompokkan, lalu menerima ringkasan, kemungkinan penyebab beserta buktinya, dan langkah yang perlu dilakukan. Sebelum dikirim, kata sandi, kunci, token, connection string, alamat email, dan rahasia panjang disamarkan. Model hanya boleh menunjuk perbaikan dari tabel di atas; selain itu dibuang, dan setiap perbaikan tetap meminta persetujuan sebelum berjalan.

![Analisis oleh model AI](../images/toolbox-ai-id.png)

## Cadangan dan pemulihan

Cadangan adalah satu berkas zip berisi:

- basis data: salinan berkas SQLite (diambil saat layanan berhenti), `pg_dump` untuk PostgreSQL (juga di dalam Docker), atau `BACKUP DATABASE` untuk SQL Server;
- kunci login, sehingga pengguna tetap masuk dan nilai terenkripsi tetap terbaca;
- berkas (lampiran, plugin) dan setelan;
- `manifest.json`, berisi SHA-256 setiap bagian.

Dengan kata sandi, berkas menjadi `.bagusbackup`: AES-256 dengan kunci dari PBKDF2 (600.000 putaran) dan HMAC-SHA256 atas seluruh isi, yang diperiksa sebelum apa pun didekripsi. Kata sandi salah atau berkas yang diubah ditolak sebelum data apa pun tersentuh, begitu juga bagian yang checksum-nya tidak cocok.

**Pulihkan** mengembalikan basis data, kunci, dan berkas, lalu menjalankan layanan. Setelan server tetap; *ambil juga setelan bisnis* membawa setelan perusahaan dari cadangan, tetapi tidak pernah alamat, port, atau sambungan basis data.

![Cadangan dan pemulihan](../images/toolbox-backup-id.png)

## Pindah ke server baru

**Pindah server** menyiapkan Bagus ERP di server lain dengan data server ini:

1. Cadangkan server ini, terenkripsi bila kata sandi diisi.
2. Kemas program dengan versi yang sama.
3. Pasang di server baru dengan skrip instalasi untuk sistemnya (Linux, macOS, atau Windows).
4. Pulihkan cadangan di sana, beserta setelan bisnis.
5. Jalankan dan periksa bahwa `/health/ready` menjawab.

Basis data di server baru berjenis sama seperti sekarang, PostgreSQL baru yang dipasang skrip, atau basis data yang sudah ada lewat connection string. Dengan nama publik, Linux mendapat HTTPS dengan Caddy. Server lama tetap berjalan sampai Anda mematikannya.

**Salin data saja** membawa data server ini ke server lain yang sudah menjalankan Bagus ERP, untuk server cadangan atau salinan uji.

![Pindah ke server baru](../images/toolbox-move-id.png)

## Laporan

**Laporan PDF** dan **Laporan Word** menulis pemeriksaan terakhir: skor, pembacaan, setiap temuan beserta perbaikannya, ringkasan log, dan bila ada, analisis AI. **Laporan** juga menampilkan apa saja yang dilakukan di server dan kapan.

## Di baris perintah

`bagus` ([CLI](developer-tools.md)) punya perintah yang sama, ditampilkan dengan Spectre.Console. Perintah ini tidak butuh ERP yang berjalan maupun API key. `--server` (`-s`) menunjuk server yang ditambahkan dengan `bagus server add`; tanpa itu, perintah bekerja di komputer ini.

```bash
bagus server add erp-jakarta --host 203.0.113.10 --user admin --key ~/.ssh/id_ed25519
bagus check -s erp-jakarta --report periksa.pdf    # kode keluar 2 bila ada temuan kritis
bagus logs -s erp-jakarta --hours 48
bagus backup -s erp-jakarta --encrypt -o cadangan  # kata sandi dari BAGUS_BACKUP_PASSWORD atau ditanyakan
bagus restore cadangan/bagus-backup-erp-jakarta-20261218-0200.bagusbackup -s erp-standby --yes
bagus move erp-baru -s erp-jakarta --database postgres --domain erp.example.com
bagus copy-data erp-standby -s erp-jakarta
bagus fix                                          # daftar perbaikan
bagus fix tighten-settings -s erp-jakarta --dry-run
bagus ai --model gpt-5-mini                        # kunci dari BAGUS_AI_KEY atau ditanyakan
bagus check -s erp-jakarta --ai --language id
```

Rahasia diambil dari `BAGUS_SSH_PASSWORD`, `BAGUS_SSH_PASSPHRASE`, `BAGUS_BACKUP_PASSWORD`, dan `BAGUS_AI_KEY`, atau ditanyakan tanpa ditampilkan; rahasia tidak pernah ditaruh di baris perintah. Cadangan setiap malam cukup satu baris di cron atau Task Scheduler.
