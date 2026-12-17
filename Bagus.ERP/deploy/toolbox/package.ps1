<#
  Builds the Windows installer of Bagus Toolbox (Inno Setup 6) and a portable zip. The program is self-contained: nobody needs .NET.
  Usage: .\deploy\toolbox\package.ps1 -Output <folder>
#>
param([Parameter(Mandatory = $true)][string]$Output)
$ErrorActionPreference = "Stop"
$root = (Resolve-Path "$PSScriptRoot\..\..").Path
$version = ([regex]::Match((Get-Content "$root\Directory.Build.props" -Raw), "<Version>([^<]+)</Version>")).Groups[1].Value
$out = (New-Item -ItemType Directory -Force $Output).FullName
$work = Join-Path ([IO.Path]::GetTempPath()) ("bagus-toolbox-" + [guid]::NewGuid())
try {
    dotnet publish "$root\tools\BagusErp.Toolbox" -c Release -r win-x64 --self-contained -o "$work\app" --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
    $iscc = (Get-Command iscc.exe -ErrorAction SilentlyContinue).Source
    if (-not $iscc) { $iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1 }
    if (-not $iscc) { throw "Inno Setup 6 is needed: winget install JRSoftware.InnoSetup" }
    & $iscc /Qp "/DVersion=$version" "/DSource=$work\app" "/DOutput=$out" "/DRoot=$root" "$PSScriptRoot\bagus-toolbox.iss"
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed" }
    Compress-Archive -Path "$work\app\*" -DestinationPath "$out\bagus-toolbox-$version-win-x64-portable.zip" -Force
    Get-ChildItem $out
}
finally { Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue }
