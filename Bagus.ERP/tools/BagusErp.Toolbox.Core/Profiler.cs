using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BagusErp.Toolbox;

public sealed record DiskUse(string Mount, long Size, long Used)
{
    public double Percent => Size == 0 ? 0 : 100.0 * Used / Size;
}

/// <summary>What a computer looks like right now, and how Bagus ERP on it is doing.</summary>
public sealed record SystemProfile
{
    public string Host { get; init; } = "";
    public string Os { get; init; } = "";
    public int Cpus { get; init; }
    /// <summary>Load average over a minute (Linux, macOS) or CPU use in percent (Windows).</summary>
    public double Load { get; init; }
    /// <summary>True on Windows, where <see cref="Load"/> is the CPU use in percent.</summary>
    public bool LoadIsPercent { get; init; }
    public string LoadText => LoadIsPercent ? $"{Load:N0}% CPU" : $"load {Load:N1}";
    public long MemoryTotal { get; init; }
    public long MemoryAvailable { get; init; }
    public double UptimeHours { get; init; }
    public List<DiskUse> Disks { get; init; } = [];
    public List<string> Runtimes { get; init; } = [];
    public string ServiceState { get; init; } = "";
    public int HealthStatus { get; init; }
    public double HealthMs { get; init; }
    public long DatabaseBytes { get; init; }
    public long DataBytes { get; init; }
    /// <summary>Addresses something listens on, such as 0.0.0.0:5080.</summary>
    public List<string> Listening { get; init; } = [];
    public DateTime At { get; init; } = DateTime.UtcNow;
    public double MemoryUsedPercent => MemoryTotal == 0 ? 0 : 100.0 * (MemoryTotal - MemoryAvailable) / MemoryTotal;
    public DiskUse? DataDisk { get; init; }
}

public static class Profiler
{
    public static async Task<SystemProfile> RunAsync(ITarget t, Installation? i, CancellationToken ct = default)
    {
        var raw = await t.MustAsync(t.Os == OsKind.Windows ? Windows(i) : Unix(t.Os, i), TimeSpan.FromMinutes(2), ct);
        var start = raw.IndexOf('{');
        var o = JsonNode.Parse(start >= 0 ? raw[start..] : "{}")!.AsObject();
        long L(string k) => o[k] is JsonValue v && long.TryParse(v.ToString(), out var n) ? n : 0;
        double D(string k) => o[k] is JsonValue v && double.TryParse(v.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0;
        string S(string k) => o[k]?.ToString().Trim() ?? "";
        var disks = (o["disks"] as JsonArray ?? []).OfType<JsonObject>().Select(d => new DiskUse(d["mount"]!.ToString(), long.Parse(d["size"]!.ToString()), long.Parse(d["used"]!.ToString())))
            .Where(d => d.Size > 0).ToList();
        var data = i?.DataDir is { } dir ? disks.Where(d => dir.Replace('\\', '/').StartsWith(d.Mount.Replace('\\', '/').TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase) || dir.Equals(d.Mount, StringComparison.OrdinalIgnoreCase)).OrderByDescending(d => d.Mount.Length).FirstOrDefault() : null;
        var health = await HealthAsync(t, i, ct);
        return new SystemProfile
        {
            Host = S("host"), Os = S("os"), Cpus = (int)L("cpus"), Load = D("load"), LoadIsPercent = t.Os == OsKind.Windows, MemoryTotal = L("memTotal"), MemoryAvailable = L("memAvailable"), UptimeHours = D("uptime") / 3600,
            Disks = disks, DataDisk = data ?? disks.OrderByDescending(d => d.Size).FirstOrDefault(),
            Runtimes = [.. S("runtimes").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)],
            ServiceState = S("service"), HealthStatus = health.Status, HealthMs = health.Ms, DatabaseBytes = L("dbBytes"), DataBytes = L("dataBytes"),
            Listening = [.. S("listening").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct()]
        };
    }

    /// <summary>The health of Bagus ERP, asked from the server itself so it works without opening any port.</summary>
    private static async Task<(int Status, double Ms)> HealthAsync(ITarget t, Installation? i, CancellationToken ct)
    {
        if (i is null) return (0, 0);
        var url = i.LocalUrl.TrimEnd('/') + "/health/ready";
        var r = await t.RunAsync(t.Os == OsKind.Windows
            ? $"try {{ $w = [Diagnostics.Stopwatch]::StartNew(); $s = (Invoke-WebRequest {t.Quote(url)} -UseBasicParsing -TimeoutSec 10).StatusCode; \"$s $($w.Elapsed.TotalMilliseconds)\" }} catch {{ \"0 0\" }}"
            : $"curl -sk -o /dev/null -m 10 -w '%{{http_code}} %{{time_total}}' {t.Quote(url)} || echo '0 0'", TimeSpan.FromSeconds(30), ct);
        var parts = r.Output.Trim().Split(' ');
        if (parts.Length < 2 || !int.TryParse(parts[0], out var status)) return (0, 0);
        var time = double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
        return (status, t.Os == OsKind.Windows ? time : time * 1000);
    }

    private static string Unix(OsKind os, Installation? i)
    {
        var db = i?.SqliteFile is { } f ? $"stat -c %s {Shell.Quote(os, f)} 2>/dev/null || stat -f %z {Shell.Quote(os, f)} 2>/dev/null || echo 0" : "echo 0";
        var data = i is null || i.Kind == InstallKind.Docker ? "echo 0" : $"du -sk {Shell.Quote(os, i.DataDir)} 2>/dev/null | awk '{{print $1*1024}}'";
        var service = i?.Kind switch
        {
            InstallKind.LinuxService => $"systemctl is-active {i.ServiceName} 2>/dev/null",
            InstallKind.MacService => $"launchctl print system/{i.ServiceName} >/dev/null 2>&1 && echo active || echo inactive",
            InstallKind.Docker => $"cd {Shell.Quote(os, i.ComposeDir!)} && docker compose ps --status running --services 2>/dev/null | grep -qx web && echo active || echo inactive",
            _ => "echo none"
        };
        return $$$"""
            j() { printf '%s' "$1" | sed 's/\\/\\\\/g; s/"/\\"/g' | tr -d '\n'; }
            if [ "$(uname -s)" = Darwin ]; then
              cpus=$(sysctl -n hw.ncpu); total=$(sysctl -n hw.memsize)
              avail=$(vm_stat | awk '/Pages free|Pages inactive|Pages speculative/ {gsub(/\./,"",$NF); s+=$NF} END {print s*4096}')
              load=$(sysctl -n vm.loadavg | awk '{print $2}'); up=$(( $(date +%s) - $(sysctl -n kern.boottime | sed 's/.*sec = \([0-9]*\).*/\1/') ))
              os="macOS $(sw_vers -productVersion)"; listen=$(netstat -anv -p tcp 2>/dev/null | awk '$6=="LISTEN" {print $4}' | tr '\n' '|')
            else
              cpus=$(nproc); total=$(awk '/MemTotal/ {print $2*1024}' /proc/meminfo); avail=$(awk '/MemAvailable/ {print $2*1024}' /proc/meminfo)
              load=$(cut -d' ' -f1 /proc/loadavg); up=$(cut -d. -f1 /proc/uptime)
              os="$( . /etc/os-release 2>/dev/null; echo "${PRETTY_NAME:-Linux}" ) $(uname -r)"; listen=$( (ss -ltnH 2>/dev/null || netstat -ltn 2>/dev/null) | awk '{for(i=1;i<=NF;i++) if ($i ~ /:[0-9]+$/) {print $i; break}}' | tr '\n' '|')
            fi
            disks=$(df -Pk 2>/dev/null | awk 'NR>1 && $1 !~ /^(tmpfs|devtmpfs|overlay|map|devfs|udev|none)/ {printf "%s{\"mount\":\"%s\",\"size\":%d,\"used\":%d}", (n++?",":""), $6, $2*1024, $3*1024}')
            runtimes=$( (dotnet --list-runtimes 2>/dev/null || /usr/share/dotnet/dotnet --list-runtimes 2>/dev/null || /usr/local/share/dotnet/dotnet --list-runtimes 2>/dev/null) | grep AspNetCore | cut -d' ' -f1,2 | tr '\n' '|')
            service=$({{{service}}}); dbBytes=$({{{db}}}); dataBytes=$({{{data}}})
            printf '{"host":"%s","os":"%s","cpus":%s,"load":%s,"memTotal":%s,"memAvailable":%s,"uptime":%s,"disks":[%s],"runtimes":"%s","service":"%s","dbBytes":%s,"dataBytes":%s,"listening":"%s"}\n' \
              "$(j "$(hostname)")" "$(j "$os")" "${cpus:-0}" "${load:-0}" "${total:-0}" "${avail:-0}" "${up:-0}" "$disks" "$(j "$runtimes")" "$(j "$service")" "${dbBytes:-0}" "${dataBytes:-0}" "$(j "$listen")"
            """;
    }

    private static string Windows(Installation? i)
    {
        var db = i?.SqliteFile is { } f ? $"(Get-Item {Shell.Quote(OsKind.Windows, f)} -ErrorAction SilentlyContinue).Length" : "0";
        var data = i is null ? "0" : $"(Get-ChildItem {Shell.Quote(OsKind.Windows, i.DataDir)} -Recurse -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum";
        var service = i?.ServiceName is { } s ? $"(Get-Service {Shell.Quote(OsKind.Windows, s)} -ErrorAction SilentlyContinue).Status" : "'none'";
        return $$"""
            $os = Get-CimInstance Win32_OperatingSystem
            $cpu = (Get-CimInstance Win32_Processor | Measure-Object -Property LoadPercentage -Average).Average
            $disks = Get-CimInstance Win32_LogicalDisk -Filter "DriveType=3" | ForEach-Object { @{ mount = $_.DeviceID + '\'; size = [long]$_.Size; used = [long]($_.Size - $_.FreeSpace) } }
            $dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
            $runtimes = if (Test-Path $dotnet) { (& $dotnet --list-runtimes | Select-String AspNetCore | ForEach-Object { ($_ -split ' ')[0..1] -join ' ' }) -join '|' } else { '' }
            $listen = (Get-NetTCPConnection -State Listen -ErrorAction SilentlyContinue | ForEach-Object { "$($_.LocalAddress):$($_.LocalPort)" }) -join '|'
            @{ host = $env:COMPUTERNAME; os = $os.Caption + ' ' + $os.Version; cpus = [Environment]::ProcessorCount; load = [double]$cpu
               memTotal = [long]$os.TotalVisibleMemorySize * 1024; memAvailable = [long]$os.FreePhysicalMemory * 1024
               uptime = [long]((Get-Date) - $os.LastBootUpTime).TotalSeconds; disks = @($disks); runtimes = $runtimes
               service = "$({{service}})"; dbBytes = [long]({{db}}); dataBytes = [long]({{data}}); listening = $listen } | ConvertTo-Json -Compress -Depth 4
            """;
    }
}
