using System.Globalization;

namespace BagusErp.Toolbox.Desktop;

/// <summary>The words of the window in English and Indonesian, by short key (bindings cannot index with spaces).</summary>
public static class Texts
{
    public static string Language { get; set; } = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "id" ? "id" : "en";

    private static readonly Dictionary<string, (string En, string Id)> All = new()
    {
        ["overview"] = ("Overview", "Ringkasan"), ["backup"] = ("Backup", "Cadangan"), ["move"] = ("Move", "Pindah server"), ["logs"] = ("Logs", "Log"),
        ["security"] = ("Security", "Keamanan"), ["ai"] = ("Ask AI", "Tanya AI"), ["reports"] = ("Reports", "Laporan"), ["servers"] = ("Servers", "Server"),
        ["checkNow"] = ("Check now", "Periksa sekarang"), ["score"] = ("health score", "skor kesehatan"), ["neverChecked"] = ("Not checked yet. Check it to see how it is doing.", "Belum diperiksa. Periksa untuk melihat keadaannya."),
        ["cpu"] = ("Processor", "Prosesor"), ["memory"] = ("Memory", "Memori"), ["disk"] = ("Disk", "Disk"), ["service"] = ("Service", "Layanan"), ["health"] = ("Answers in", "Menjawab dalam"),
        ["findings"] = ("Findings", "Temuan"), ["nothing"] = ("Nothing to report. Check again after changes.", "Tidak ada temuan. Periksa lagi setelah ada perubahan."),
        ["fix"] = ("Fix", "Perbaiki"), ["backupNow"] = ("Back up now", "Cadangkan sekarang"), ["encrypt"] = ("Encrypt with a password", "Enkripsi dengan kata sandi"),
        ["password"] = ("Password", "Kata sandi"), ["folder"] = ("Folder", "Folder"), ["backups"] = ("Backups made here", "Cadangan yang dibuat di sini"),
        ["restore"] = ("Restore a backup", "Pulihkan cadangan"), ["chooseFile"] = ("Choose a backup", "Pilih cadangan"), ["withSettings"] = ("Also take over the business settings", "Ambil juga setelan bisnis"),
        ["restoreNow"] = ("Restore", "Pulihkan"), ["moveTitle"] = ("Move to a new server", "Pindah ke server baru"),
        ["moveText"] = ("The same version is installed on the new server with the install script; then the database, the sign-in keys, the files and the business settings follow. The old server keeps running.", "Versi yang sama dipasang di server baru dengan skrip instalasi; lalu basis data, kunci login, berkas, dan setelan bisnis ikut. Server lama tetap berjalan."),
        ["from"] = ("From", "Dari"), ["to"] = ("To", "Ke"), ["database"] = ("Database on the new server", "Basis data di server baru"),
        ["dbSame"] = ("The same kind as now", "Jenis yang sama seperti sekarang"), ["dbPostgres"] = ("Install PostgreSQL there", "Pasang PostgreSQL di sana"), ["dbExisting"] = ("An existing database", "Basis data yang sudah ada"),
        ["connection"] = ("Connection string", "Connection string"), ["domain"] = ("Public name (HTTPS on Linux)", "Nama publik (HTTPS di Linux)"), ["startMove"] = ("Move", "Pindahkan"), ["copyData"] = ("Only copy the data", "Salin data saja"),
        ["hours"] = ("Hours", "Jam"), ["readLog"] = ("Read the log", "Baca log"), ["perHour"] = ("Warnings and errors per hour", "Peringatan dan galat per jam"), ["refused"] = ("Refused sign-ins", "Login ditolak"), ["sshFailed"] = ("Failed SSH sign-ins", "Login SSH gagal"),
        ["securityText"] = ("What the last check found about safety, and the fixes the toolbox can make.", "Temuan pemeriksaan terakhir tentang keamanan, dan perbaikan yang bisa dilakukan toolbox."),
        ["catalogue"] = ("Fixes the toolbox knows", "Perbaikan yang dikenal toolbox"),
        ["aiText"] = ("The AI reads the last check without passwords, keys or e-mail addresses, and may only suggest fixes from the list.", "AI membaca pemeriksaan terakhir tanpa kata sandi, kunci, atau alamat email, dan hanya boleh menyarankan perbaikan dari daftar."),
        ["endpoint"] = ("Address (empty for OpenAI)", "Alamat (kosong untuk OpenAI)"), ["model"] = ("Model", "Model"), ["apiKey"] = ("API key", "API key"), ["saveAi"] = ("Save", "Simpan"), ["analyze"] = ("Analyze the last check", "Analisis pemeriksaan terakhir"),
        ["causes"] = ("Likely causes", "Kemungkinan penyebab"), ["actions"] = ("What to do", "Yang perlu dilakukan"),
        ["pdf"] = ("PDF report", "Laporan PDF"), ["word"] = ("Word report", "Laporan Word"), ["history"] = ("What happened on this server", "Riwayat di server ini"),
        ["addServer"] = ("Add a server", "Tambah server"), ["name"] = ("Name", "Nama"), ["host"] = ("Address", "Alamat"), ["port"] = ("Port", "Port"), ["user"] = ("User", "Pengguna"),
        ["keyFile"] = ("Private key file (instead of a password)", "Berkas kunci privat (alih-alih kata sandi)"), ["appDir"] = ("Folder of Bagus ERP, if not installed by script", "Folder Bagus ERP, bila tidak dipasang dengan skrip"),
        ["connectSave"] = ("Connect and save", "Sambungkan dan simpan"), ["remove"] = ("Remove", "Hapus"), ["cancel"] = ("Cancel", "Batal"), ["run"] = ("Run it", "Jalankan"),
        ["willDo"] = ("This is what will be done", "Inilah yang akan dilakukan"), ["highRisk"] = ("High risk: read it carefully.", "Risiko tinggi: baca dengan teliti."),
        ["noInstall"] = ("No Bagus ERP found here", "Bagus ERP tidak ditemukan di sini"), ["thisComputer"] = ("This computer", "Komputer ini"),
        ["movePlan"] = ("1  Back up the old server, encrypted when you give a password\n2  Pack the same version of the program\n3  Install it on the new server with the install script\n4  Put the database, sign-in keys, files and settings back\n5  Start it and check that it answers", "1  Cadangkan server lama, terenkripsi bila kata sandi diisi\n2  Kemas versi program yang sama\n3  Pasang di server baru dengan skrip instalasi\n4  Kembalikan basis data, kunci login, berkas, dan setelan\n5  Jalankan dan periksa bahwa ia menjawab"),
        ["moveSteps"] = ("Steps", "Langkah"), ["movePassword"] = ("Password for the backup on the way", "Kata sandi cadangan selama perjalanan"),
        ["credit"] = ("Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil", "Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil"),
    };

    public static Dictionary<string, string> Current() => All.ToDictionary(x => x.Key, x => Language == "id" ? x.Value.Id : x.Value.En);
}
