# Builds FusionDesk.exe with the C# compiler that ships with Windows (.NET Framework 4.x).
# -OutDir: where the exe goes (default: bin\ next to this script).
param([string]$OutDir)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw   = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wmd  = "$env:WINDIR\System32\WinMetadata"
$out  = if ($OutDir) { $OutDir } else { Join-Path $root 'bin' }
New-Item -ItemType Directory -Force $out | Out-Null

$refs = @(
    "$fw\System.dll", "$fw\System.Drawing.dll", "$fw\System.Windows.Forms.dll",
    "$fw\System.Runtime.dll", "$fw\System.Runtime.WindowsRuntime.dll",
    "$wmd\Windows.Foundation.winmd", "$wmd\Windows.Media.winmd", "$wmd\Windows.Storage.winmd",
    "$wmd\Windows.Devices.winmd", "$wmd\Windows.System.winmd", "$fw\System.Data.dll"
) | ForEach-Object { "/r:$_" }

$src = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }

& "$fw\csc.exe" /nologo /target:winexe /optimize+ /platform:x64 /codepage:65001 `
    "/out:$out\FusionDesk.exe" @refs @src
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
Write-Host "OK -> $out\FusionDesk.exe"
