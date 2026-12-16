using System.Diagnostics;
using System.Text;

namespace BagusErp.DevKit;

/// <summary>Runs a command line and passes its output on line by line.</summary>
public static class Shell
{
    /// <param name="line">Runs in the shell of the system, because npm and others are scripts on Windows. "{;}" is the separator of a class path.</param>
    public static async Task<int> RunAsync(string line, string folder, Action<string> output, IReadOnlyDictionary<string, string?>? environment = null, CancellationToken ct = default)
    {
        line = line.Replace("{;}", OperatingSystem.IsWindows() ? ";" : ":");
        var info = OperatingSystem.IsWindows() ? new ProcessStartInfo("cmd.exe") { Arguments = $"/d /s /c \"{line}\"" } : new ProcessStartInfo("/bin/sh") { ArgumentList = { "-c", line } };
        return await RunAsync(info, folder, output, environment, ct);
    }

    public static Task<int> RunAsync(string program, IEnumerable<string> arguments, string folder, Action<string> output, IReadOnlyDictionary<string, string?>? environment = null, CancellationToken ct = default)
    {
        var info = new ProcessStartInfo(program);
        foreach (var a in arguments) info.ArgumentList.Add(a);
        return RunAsync(info, folder, output, environment, ct);
    }

    private static async Task<int> RunAsync(ProcessStartInfo info, string folder, Action<string> output, IReadOnlyDictionary<string, string?>? environment, CancellationToken ct)
    {
        (info.WorkingDirectory, info.UseShellExecute, info.CreateNoWindow, info.RedirectStandardOutput, info.RedirectStandardError, info.RedirectStandardInput) = (folder, false, true, true, true, true);
        (info.StandardOutputEncoding, info.StandardErrorEncoding) = (Encoding.UTF8, Encoding.UTF8);
        info.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        info.Environment["PYTHONUTF8"] = "1";
        foreach (var (k, v) in environment ?? new Dictionary<string, string?>()) info.Environment[k] = v;
        using var process = new Process { StartInfo = info };
        var gate = new Lock();
        void Line(object _, DataReceivedEventArgs e) { if (e.Data is { } text) lock (gate) output(text); }
        process.OutputDataReceived += Line;
        process.ErrorDataReceived += Line;
        try { process.Start(); }
        catch (System.ComponentModel.Win32Exception e) { throw new InvalidOperationException($"{info.FileName} could not be started: {e.Message}"); }
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try { await process.WaitForExitAsync(ct); }
        catch (OperationCanceledException)
        {
            // Development servers start child processes; stopping only the shell would leave them running.
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw;
        }
        return process.ExitCode;
    }
}
