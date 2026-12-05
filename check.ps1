# Checks the FusionDesk build. It builds the program, starts it the same way it starts at logon (the FusionDesk task, if there is one), and reads the log: whether the program started, which settings and photo were loaded, and whether there were errors after the start.
# At the end it saves a snapshot of the island to the temporary folder, where you can open it and look at it.
# Run from the project folder: powershell -ExecutionPolicy Bypass -File check.ps1

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$bin = Join-Path $root 'bin'
$exe = Join-Path $bin 'FusionDesk.exe'
$log = Join-Path $env:APPDATA 'FusionDesk\log.txt'
$shot = Join-Path $env:TEMP 'FusionDesk-island.png'
$pattern = '^\s*(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d) \[([A-Z]+)\]\s?(.*)$'

# The lines of the log written since a moment: the last text of each tag ([START], [SETTINGS], [LOOK] and so on).
function Get-LogSince([datetime]$since) {
    $result = @{}
    if (-not (Test-Path $log)) { return $result }
    foreach ($line in (Get-Content $log)) {
        $m = [regex]::Match($line, $pattern)
        if (-not $m.Success) { continue }
        $at = [datetime]::ParseExact($m.Groups[1].Value, 'yyyy-MM-dd HH:mm:ss', [Globalization.CultureInfo]::InvariantCulture)
        if ($at -ge $since) { $result[$m.Groups[2].Value] = $m.Groups[3].Value.Trim() }
    }
    return $result
}

Write-Host '== Stopping the running program'
Get-Process -Name FusionDesk -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 800

Write-Host '== Build'
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'build.ps1')
if ($LASTEXITCODE -ne 0) { Write-Host 'RESULT: the build failed'; exit 1 }

Write-Host '== Start'
$started = Get-Date
cmd /c "schtasks /query /tn FusionDesk >nul 2>nul"
if ($LASTEXITCODE -eq 0) {
    schtasks /run /tn FusionDesk > $null
    Write-Host '   through the FusionDesk task (as at logon)'
} else {
    Start-Process -FilePath $exe -WorkingDirectory $bin
    Write-Host '   directly: there is no FusionDesk task'
}

Write-Host '== Waiting for START in the log (up to 30 s)'
$since = $started.AddSeconds(-2)
$deadline = (Get-Date).AddSeconds(30)
do {
    Start-Sleep -Milliseconds 500
    $seen = Get-LogSince $since
} while (-not $seen.ContainsKey('START') -and (Get-Date) -lt $deadline)
if (-not $seen.ContainsKey('START')) { Write-Host 'RESULT: START did not appear in the log; the program did not start'; exit 1 }

Start-Sleep -Seconds 5   # the island draws its first frames and reads the photo
$seen = Get-LogSince $since

Write-Host ''
Write-Host ('START: yes, FusionDesk processes: ' + @(Get-Process -Name FusionDesk -ErrorAction SilentlyContinue).Count)
if ($seen.ContainsKey('SETTINGS')) { Write-Host ('Settings: ' + $seen['SETTINGS']) } else { Write-Host 'Settings: no SETTINGS line' }
$bad = @('LOOK', 'UI', 'FATAL') | Where-Object { $seen.ContainsKey($_) }
if ($bad) { Write-Host ('ERRORS after the start: ' + ($bad -join ', ') + ' (see the log)') } else { Write-Host 'No errors after the start' }

Add-Type -TypeDefinition @'
using System.Runtime.InteropServices;
public static class CheckDpi { [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); }
'@
[CheckDpi]::SetProcessDPIAware() | Out-Null
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
$screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$w = 800
$h = 160
$bmp = New-Object -TypeName System.Drawing.Bitmap -ArgumentList $w, $h
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen([int](($screen.Width - $w) / 2), 0, 0, 0, $bmp.Size)
$g.Dispose()
$bmp.Save($shot, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Host ('Island snapshot: ' + $shot)
Write-Host 'RESULT: the start was checked; look at the snapshot yourself.'
