using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace BagusErp.Toolbox;

public enum OsKind { Linux, MacOs, Windows }

public sealed record CommandResult(int ExitCode, string Output, string Error)
{
    public bool Ok => ExitCode == 0;
    public string Text => (Output + (Error.Length > 0 ? "\n" + Error : "")).Trim();
}

/// <summary>
/// A computer the toolbox works on: this one, or a server over SSH. Commands run in bash (Linux, macOS) or PowerShell (Windows); files
/// move as streams so large backups never sit in memory.
/// </summary>
public interface ITarget : IAsyncDisposable
{
    string Name { get; }
    OsKind Os { get; }
    bool IsLocal { get; }
    Task<CommandResult> RunAsync(string script, TimeSpan? timeout = null, CancellationToken ct = default);
    Task DownloadAsync(string path, Stream into, CancellationToken ct = default);
    Task UploadAsync(Stream from, string path, CancellationToken ct = default);
}

public static class TargetExtensions
{
    /// <summary>Runs and throws with the output when the command fails.</summary>
    public static async Task<string> MustAsync(this ITarget t, string script, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        var r = await t.RunAsync(script, timeout, ct);
        return r.Ok ? r.Output : throw new ToolboxException($"Command failed on {t.Name} ({r.ExitCode}): {Trim(r.Text)}");
    }

    public static async Task<string> ReadTextAsync(this ITarget t, string path, CancellationToken ct = default)
    {
        using var buffer = new MemoryStream();
        await t.DownloadAsync(path, buffer, ct);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    public static Task WriteTextAsync(this ITarget t, string path, string text, CancellationToken ct = default) => t.UploadAsync(new MemoryStream(Encoding.UTF8.GetBytes(text)), path, ct);

    /// <summary>A path in the temporary folder of the target.</summary>
    public static string Temp(this ITarget t, string name) => t.Os == OsKind.Windows ? $"$env:TEMP\\{name}" : $"/tmp/{name}";

    /// <summary>Quotes a value for the shell of the target.</summary>
    public static string Quote(this ITarget t, string value) => Shell.Quote(t.Os, value);

    private static string Trim(string s) => s.Length > 600 ? s[..600] + "…" : s;
}

public static class Shell
{
    public static string Quote(OsKind os, string value) => os == OsKind.Windows ? "'" + value.Replace("'", "''") + "'" : "'" + value.Replace("'", "'\\''") + "'";
}

public sealed class ToolboxException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The computer the toolbox runs on.</summary>
public sealed class LocalTarget : ITarget
{
    public string Name { get; } = Environment.MachineName;
    public OsKind Os { get; } = OperatingSystem.IsWindows() ? OsKind.Windows : OperatingSystem.IsMacOS() ? OsKind.MacOs : OsKind.Linux;
    public bool IsLocal => true;

    public async Task<CommandResult> RunAsync(string script, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        // PowerShell reads standard input line by line, which breaks statements over several lines: it gets a file in the user's own
        // temporary folder instead. bash takes the script on standard input, so it never shows in the process list.
        string? file = null;
        ProcessStartInfo info;
        if (Os == OsKind.Windows)
        {
            file = Path.Combine(Path.GetTempPath(), $"bagus-toolbox-{Guid.NewGuid():N}.ps1");
            await File.WriteAllTextAsync(file, "$ProgressPreference='SilentlyContinue'; [Console]::OutputEncoding=[Text.Encoding]::UTF8\n" + script, new UTF8Encoding(true), ct);
            info = new ProcessStartInfo("powershell.exe") { ArgumentList = { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", file } };
        }
        else info = new ProcessStartInfo("/bin/bash") { ArgumentList = { "-s" } };
        (info.RedirectStandardInput, info.RedirectStandardOutput, info.RedirectStandardError, info.UseShellExecute, info.CreateNoWindow) = (true, true, true, false, true);
        (info.StandardOutputEncoding, info.StandardErrorEncoding) = (Encoding.UTF8, Encoding.UTF8);
        try
        {
            using var p = Process.Start(info) ?? throw new ToolboxException("Could not start a shell.");
            if (file is null) await p.StandardInput.WriteAsync(script.Replace("\r\n", "\n") + "\n");
            p.StandardInput.Close();
            var output = p.StandardOutput.ReadToEndAsync(ct);
            var error = p.StandardError.ReadToEndAsync(ct);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(timeout ?? TimeSpan.FromMinutes(10));
            try { await p.WaitForExitAsync(limit.Token); }
            catch (OperationCanceledException) { try { p.Kill(true); } catch (InvalidOperationException) { } throw new ToolboxException("The command took too long and was stopped."); }
            return new(p.ExitCode, await output, await error);
        }
        finally { if (file is not null) File.Delete(file); }
    }

    public async Task DownloadAsync(string path, Stream into, CancellationToken ct = default)
    {
        await using var f = File.OpenRead(Expand(path));
        await f.CopyToAsync(into, ct);
    }

    public async Task UploadAsync(Stream from, string path, CancellationToken ct = default)
    {
        path = Expand(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var f = File.Create(path);
        await from.CopyToAsync(f, ct);
    }

    private string Expand(string path) => Environment.ExpandEnvironmentVariables(path.Replace("$env:TEMP", Path.GetTempPath().TrimEnd('\\', '/')).Replace("/tmp/", Os == OsKind.Windows ? Path.GetTempPath() : "/tmp/"));

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <param name="Fingerprint">SHA-256 of the host key, as base64. Empty on the first connection; the key seen then is kept and checked every time after.</param>
public sealed record SshSettings(string Host, int Port, string User, string? Password, string? KeyFile, string? KeyPassphrase, string Fingerprint);

/// <summary>A server over SSH. The host key is pinned: a changed key stops the connection, as it would mean someone in between.</summary>
public sealed class SshTarget : ITarget
{
    private readonly SshClient _ssh;
    private readonly SftpClient _sftp;
    private readonly SshSettings _settings;
    public string Name => _settings.Host;
    public OsKind Os { get; private set; } = OsKind.Linux;
    public bool IsLocal => false;
    /// <summary>The host key that was seen, to keep for the next time.</summary>
    public string SeenFingerprint { get; private set; } = "";

    private SshTarget(SshSettings s, ConnectionInfo info)
    {
        _settings = s;
        _ssh = new SshClient(info);
        _sftp = new SftpClient(info);
        foreach (var client in new BaseClient[] { _ssh, _sftp })
            client.HostKeyReceived += (_, e) =>
            {
                SeenFingerprint = Convert.ToBase64String(SHA256.HashData(e.HostKey));
                e.CanTrust = s.Fingerprint.Length == 0 || s.Fingerprint == SeenFingerprint;
            };
    }

    public static async Task<SshTarget> ConnectAsync(SshSettings s, CancellationToken ct = default)
    {
        var methods = new List<AuthenticationMethod>();
        if (s.KeyFile is { Length: > 0 } key) methods.Add(new PrivateKeyAuthenticationMethod(s.User, s.KeyPassphrase is { Length: > 0 } pass ? new PrivateKeyFile(key, pass) : new PrivateKeyFile(key)));
        if (s.Password is { Length: > 0 } password) methods.Add(new PasswordAuthenticationMethod(s.User, password));
        if (methods.Count == 0) throw new ToolboxException("Give a password or a private key for SSH.");
        var target = new SshTarget(s, new ConnectionInfo(s.Host, s.Port, s.User, [.. methods]) { Timeout = TimeSpan.FromSeconds(20) });
        try
        {
            await target._ssh.ConnectAsync(ct);
            await target._sftp.ConnectAsync(ct);
        }
        catch (SshConnectionException e) when (e.Message.Contains("Key exchange negotiation failed", StringComparison.OrdinalIgnoreCase) || s.Fingerprint.Length > 0 && target.SeenFingerprint != s.Fingerprint)
        {
            target._ssh.Dispose(); target._sftp.Dispose();
            throw new ToolboxException($"The host key of {s.Host} changed. If the server was rebuilt, forget its key; otherwise someone may be in between.", e);
        }
        catch (Exception e) when (e is SshException or System.Net.Sockets.SocketException or SshAuthenticationException)
        {
            target._ssh.Dispose(); target._sftp.Dispose();
            throw new ToolboxException($"Could not connect to {s.Host}: {e.Message}", e);
        }
        // Windows servers with OpenSSH answer "ver" with "Microsoft Windows".
        var probe = target._ssh.RunCommand("uname -s 2>/dev/null || ver");
        target.Os = probe.Result.Contains("Darwin") ? OsKind.MacOs : probe.Result.Contains("Linux") ? OsKind.Linux : probe.Result.Contains("Windows") ? OsKind.Windows : OsKind.Linux;
        return target;
    }

    public async Task<CommandResult> RunAsync(string script, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        // The script never goes on the command line, where the process list of the server would show it, passwords included:
        // bash gets it on standard input, PowerShell as a file in the user's temporary folder that is removed afterwards.
        string line, text = script.Replace("\r\n", "\n") + "\n";
        string? file = null;
        if (Os == OsKind.Windows)
        {
            file = await ResolveAsync($"$env:TEMP\\bagus-toolbox-{Guid.NewGuid():N}.ps1", ct);
            await _sftp.UploadFileAsync(new MemoryStream([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("$ProgressPreference='SilentlyContinue'\n" + text)]), file, ct);
            // The default shell of OpenSSH on Windows may be cmd or PowerShell; this line means the same in both.
            line = $"powershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{file.TrimStart('/').Replace('/', '\\')}\"";
        }
        else line = "bash -s";
        using var command = _ssh.CreateCommand(line);
        command.CommandTimeout = timeout ?? TimeSpan.FromMinutes(10);
        var running = command.ExecuteAsync(ct);
        await using (var input = command.CreateInputStream())
            if (file is null) await input.WriteAsync(Encoding.UTF8.GetBytes(text), ct);
        try { await running; }
        catch (SshOperationTimeoutException) { throw new ToolboxException("The command took too long and was stopped."); }
        finally { if (file is not null) try { await _sftp.DeleteFileAsync(file, CancellationToken.None); } catch (SshException) { } }
        return new(command.ExitStatus ?? -1, command.Result, command.Error);
    }

    public async Task DownloadAsync(string path, Stream into, CancellationToken ct = default) => await _sftp.DownloadFileAsync(await ResolveAsync(path, ct), into, ct);

    public async Task UploadAsync(Stream from, string path, CancellationToken ct = default) => await _sftp.UploadFileAsync(from, await ResolveAsync(path, ct), ct);

    /// <summary>SFTP does not know $env:TEMP; on Windows it is asked for once.</summary>
    private string? _windowsTemp;
    private async Task<string> ResolveAsync(string path, CancellationToken ct)
    {
        if (Os != OsKind.Windows || !path.Contains("$env:TEMP")) return path;
        _windowsTemp ??= (await this.MustAsync("$env:TEMP", ct: ct)).Trim();
        return "/" + path.Replace("$env:TEMP", _windowsTemp).Replace('\\', '/');
    }

    public ValueTask DisposeAsync()
    {
        _sftp.Dispose();
        _ssh.Dispose();
        return ValueTask.CompletedTask;
    }
}
