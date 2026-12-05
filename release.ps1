# Builds the release files into dist\ :
#   FusionDesk.zip        the program (FusionDesk.exe) and the default look (settings-template.ini)
#   FusionDeskSetup.exe   the installer: downloads FusionDesk.zip from GitHub and checks its SHA-256 (built in)
#   SHA256SUMS.txt        checksums of the two files above
# Usage: powershell -ExecutionPolicy Bypass -File release.ps1 -Owner <your GitHub login>
param(
    [Parameter(Mandatory = $true)][string]$Owner,
    [string]$Repo = 'FusionDesk'
)
$ErrorActionPreference = 'Stop'
$root  = $PSScriptRoot
$fw    = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$dist  = Join-Path $root 'dist'
$stage = Join-Path $dist 'stage'
$work  = Join-Path $dist 'build'

Remove-Item $stage, $work -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $stage, $work | Out-Null

# 1. The program and the default look.
& (Join-Path $root 'build.ps1') -OutDir $stage
Copy-Item (Join-Path $root 'template\settings.ini') (Join-Path $stage 'settings-template.ini')

# 2. The archive.
$zip = Join-Path $dist 'FusionDesk.zip'
Remove-Item $zip -Force -ErrorAction SilentlyContinue
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -CompressionLevel Optimal
$zipHash = (Get-FileHash -Algorithm SHA256 $zip).Hash

# 3. The installer, with the address of the archive and its checksum built in.
$url = "https://github.com/$Owner/$Repo/releases/latest/download/FusionDesk.zip"
@"
namespace FusionDeskSetup
{
    static class Embedded
    {
        public const string Url = "$url";
        public const string ZipSha256 = "$zipHash";
    }
}
"@ | Set-Content -Encoding UTF8 (Join-Path $work 'Embedded.cs')
$src  = @(Get-ChildItem (Join-Path $root 'setup') -Filter *.cs | ForEach-Object { $_.FullName }) + (Join-Path $work 'Embedded.cs')
$refs = @('System.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll') | ForEach-Object { "/r:$fw\$_" }
$setup = Join-Path $dist 'FusionDeskSetup.exe'
& "$fw\csc.exe" /nologo /target:winexe /optimize+ /platform:anycpu /codepage:65001 "/out:$setup" @refs @src
if ($LASTEXITCODE -ne 0) { throw 'Installer build failed' }

# 4. Checksums.
$setupHash = (Get-FileHash -Algorithm SHA256 $setup).Hash
@("$zipHash  FusionDesk.zip", "$setupHash  FusionDeskSetup.exe") | Set-Content -Encoding ASCII (Join-Path $dist 'SHA256SUMS.txt')
Write-Host "OK -> $zip, $setup, SHA256SUMS.txt"
