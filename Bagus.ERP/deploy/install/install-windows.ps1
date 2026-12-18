<#
.SYNOPSIS
Installs or updates Bagus ERP on Windows as a Windows service.

.DESCRIPTION
Run in PowerShell as administrator:

  irm https://raw.githubusercontent.com/DotNetVibeCoderz/Vibe_ERP/main/Bagus.ERP/deploy/install/install-windows.ps1 -OutFile install-windows.ps1
  .\install-windows.ps1 -Demo
  .\install-windows.ps1 -Database SqlServer -Connection "Server=.\SQLEXPRESS;Database=Bagus;Trusted_Connection=True;TrustServerCertificate=True"

Run it again to update: the settings and the data in C:\ProgramData\BagusERP stay.
Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil.
#>
[CmdletBinding()]
param(
    [switch]$Demo,
    [ValidateSet("PostgreSql", "SqlServer", "MySql")][string]$Database,
    [string]$Connection,
    [int]$Port = 5080,
    [string]$Company = "My Company",
    [string]$AdminPassword,
    [string]$BaseUrl,
    [string]$Version,
    [string]$Package,
    [string]$InstallDir = "$env:ProgramFiles\BagusERP",
    [string]$DataDir = "$env:ProgramData\BagusERP",
    [switch]$Uninstall,
    [switch]$Purge
)
$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$Repo = "DotNetVibeCoderz/Vibe_ERP"
$ServiceName = "BagusERP"
function Say($text) { Write-Host "==> $text" -ForegroundColor Cyan }
function Fail($text) { Write-Host "Error: $text" -ForegroundColor Red; exit 1 }
function New-Secret([int]$length) { -join ((48..57) + (65..90) + (97..122) | Get-Random -Count $length | ForEach-Object { [char]$_ }) }

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) { Fail "Run PowerShell as administrator." }

if ($Uninstall) {
    if (Get-Service $ServiceName -ErrorAction SilentlyContinue) { Stop-Service $ServiceName -Force -ErrorAction SilentlyContinue; sc.exe delete $ServiceName | Out-Null }
    Remove-Item $InstallDir, "$InstallDir.previous" -Recurse -Force -ErrorAction SilentlyContinue
    if ($Purge) { Remove-Item $DataDir -Recurse -Force -ErrorAction SilentlyContinue; Say "Data and settings deleted" } else { Say "Data and settings kept in $DataDir" }
    exit 0
}

$settingsFile = Join-Path $DataDir "settings.json"
$first = -not (Test-Path $settingsFile)
if ($first -and -not $Demo -and -not $Connection) { Fail "Choose a database: -Demo, or -Database PostgreSql|SqlServer|MySql -Connection '...'" }

$work = Join-Path ([IO.Path]::GetTempPath()) ("bagus-erp-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory $work | Out-Null
try {
    if (-not $Package) {
        if (-not $Version) {
            $Version = ((Invoke-RestMethod "https://api.github.com/repos/$Repo/releases/latest").tag_name) -replace '^bagus-erp-v', ''
            if (-not $Version) { Fail "Could not find the latest release. Give -Version." }
        }
        $Version = $Version.TrimStart('v')
        $name = "bagus-erp-host-$Version.zip"
        Say "Downloading Bagus ERP $Version"
        $Package = Join-Path $work $name
        Invoke-WebRequest "https://github.com/$Repo/releases/download/bagus-erp-v$Version/$name" -OutFile $Package -UseBasicParsing
        # GitHub records a SHA-256 for each release file; the download must match it.
        $asset = (Invoke-RestMethod "https://api.github.com/repos/$Repo/releases/tags/bagus-erp-v$Version").assets | Where-Object name -eq $name
        if ($asset.digest -match '^sha256:(?<hash>[0-9a-f]+)$') {
            if ((Get-FileHash $Package -Algorithm SHA256).Hash -ne $Matches.hash) { Fail "The download does not match the checksum of the release." }
            Say "Checksum matches"
        } else { Write-Warning "The release gives no checksum; the file was not verified." }
    }
    if (-not (Test-Path $Package)) { Fail "$Package does not exist." }

    $dotnet = Join-Path $env:ProgramFiles "dotnet\dotnet.exe"
    $hasRuntime = (Test-Path $dotnet) -and ((& $dotnet --list-runtimes) -match '^Microsoft\.AspNetCore\.App 10\.')
    if (-not $hasRuntime) {
        Say "Installing the ASP.NET Core 10 runtime"
        Invoke-WebRequest "https://dot.net/v1/dotnet-install.ps1" -OutFile "$work\dotnet-install.ps1" -UseBasicParsing
        & "$work\dotnet-install.ps1" -Channel 10.0 -Runtime aspnetcore -InstallDir (Join-Path $env:ProgramFiles "dotnet") | Out-Null
    }

    Say "Installing into $InstallDir"
    $service = Get-Service $ServiceName -ErrorAction SilentlyContinue
    if ($service -and $service.Status -ne "Stopped") { Stop-Service $ServiceName -Force; (Get-Service $ServiceName).WaitForStatus("Stopped", "00:01:00") }
    Remove-Item "$InstallDir.previous" -Recurse -Force -ErrorAction SilentlyContinue
    if (Test-Path $InstallDir) { Move-Item $InstallDir "$InstallDir.previous" }
    Expand-Archive $Package $InstallDir
    if (-not (Test-Path "$InstallDir\BagusErp.Web.dll")) { Fail "The package has no BagusErp.Web.dll." }
    New-Item -ItemType Directory -Force "$InstallDir\App_Data", "$DataDir\keys", "$DataDir\files", "$DataDir\plugins" | Out-Null

    if ($first) {
        if (-not $AdminPassword) { $AdminPassword = New-Secret 16 }
        $provider = $Database
        if ($Demo) { $provider = "Sqlite"; $Connection = "Data Source=$DataDir\bagus.db" }
        $settings = [ordered]@{
            ASPNETCORE_ENVIRONMENT = "Production"; ASPNETCORE_URLS = "http://127.0.0.1:$Port"; ASPNETCORE_FORWARDEDHEADERS_ENABLED = "true"
            App__BaseUrl = $(if ($BaseUrl) { $BaseUrl } else { "http://localhost:$Port" })
            Database__Provider = $provider; ConnectionStrings__Default = $Connection
            DataProtection__Path = "$DataDir\keys"; Storage__Path = "$DataDir\files"; Plugins__Path = "$DataDir\plugins"
            Setup__CompanyName = $Company; Setup__AdminPassword = $AdminPassword; Demo__Enabled = "$([bool]$Demo)".ToLowerInvariant()
        }
        $settings | ConvertTo-Json | Set-Content $settingsFile -Encoding UTF8
    }
    $settings = Get-Content $settingsFile -Raw | ConvertFrom-Json

    # Only administrators and the service read the settings and the data.
    icacls $DataDir /inheritance:r /grant:r "*S-1-5-32-544:(OI)(CI)F" "*S-1-5-18:(OI)(CI)F" "*S-1-5-19:(OI)(CI)M" | Out-Null
    icacls "$InstallDir\App_Data" /grant "*S-1-5-19:(OI)(CI)M" | Out-Null

    if (-not (Get-Service $ServiceName -ErrorAction SilentlyContinue)) {
        New-Service -Name $ServiceName -DisplayName "Bagus ERP" -Description "Bagus ERP web host. Dibuat oleh Gravicode Studios dipimpin oleh Kang Fadhil." `
            -BinaryPathName "`"$dotnet`" `"$InstallDir\BagusErp.Web.dll`"" -StartupType Automatic | Out-Null
        sc.exe config $ServiceName obj= "NT AUTHORITY\LocalService" password= "" | Out-Null
        sc.exe failure $ServiceName reset= 86400 actions= restart/5000/restart/5000/restart/30000 | Out-Null
    }
    # The settings reach the service as its environment.
    $environment = @("ASPNETCORE_CONTENTROOT=$InstallDir") + ($settings.PSObject.Properties | ForEach-Object { "$($_.Name)=$($_.Value)" })
    Set-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Services\$ServiceName" -Name Environment -Type MultiString -Value $environment

    Say "Starting (the first start prepares the database, which can take a minute)"
    Start-Service $ServiceName
    $ready = $false
    for ($i = 0; $i -lt 150 -and -not $ready; $i++) {
        try { $ready = (Invoke-WebRequest "http://127.0.0.1:$Port/health/ready" -UseBasicParsing -TimeoutSec 5).StatusCode -eq 200 } catch { Start-Sleep 2 }
    }
    if (-not $ready) {
        Get-WinEvent -FilterHashtable @{ LogName = "Application"; StartTime = (Get-Date).AddMinutes(-10) } -MaxEvents 20 -ErrorAction SilentlyContinue | Where-Object ProviderName -match "BagusERP|\.NET Runtime" | Format-List Message
        Fail "Bagus ERP did not start. Settings are in $settingsFile."
    }
} finally { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }

Write-Host ""
Say "Bagus ERP is running at http://localhost:$Port"
if ($first) {
    if ($Demo) { Write-Host "  Sign in: admin / Demo12345!" } else { Write-Host "  Sign in: admin / $AdminPassword  (change it after signing in)" }
}
Write-Host "  Settings: $settingsFile (run this script again after a change)"
Write-Host "  For other computers, put IIS, Caddy or Nginx with HTTPS in front of http://127.0.0.1:$Port."
