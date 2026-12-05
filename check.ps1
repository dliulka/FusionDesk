# Проверка сборки FusionDesk. Собирает программу, запускает её так же, как при входе в систему (задача FusionDesk, если она
# есть), и читает журнал: стартовала ли программа, какие настройки и фото загружены, нет ли ошибок после запуска.
# В конце сохраняет снимок островка в папку временных файлов: его можно открыть и посмотреть.
# Запуск из папки проекта: powershell -ExecutionPolicy Bypass -File check.ps1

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

Write-Host '== Остановка текущей программы'
Get-Process -Name FusionDesk -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 800

Write-Host '== Сборка'
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'build.ps1')
if ($LASTEXITCODE -ne 0) { Write-Host 'РЕЗУЛЬТАТ: сборка не прошла'; exit 1 }

Write-Host '== Запуск'
$started = Get-Date
cmd /c "schtasks /query /tn FusionDesk >nul 2>nul"
if ($LASTEXITCODE -eq 0) {
    schtasks /run /tn FusionDesk > $null
    Write-Host '   через задачу FusionDesk (как при входе в систему)'
} else {
    Start-Process -FilePath $exe -WorkingDirectory $bin
    Write-Host '   напрямую: задачи FusionDesk нет'
}

Write-Host '== Ожидание START в журнале (до 30 с)'
$since = $started.AddSeconds(-2)
$deadline = (Get-Date).AddSeconds(30)
do {
    Start-Sleep -Milliseconds 500
    $seen = Get-LogSince $since
} while (-not $seen.ContainsKey('START') -and (Get-Date) -lt $deadline)
if (-not $seen.ContainsKey('START')) { Write-Host 'РЕЗУЛЬТАТ: START не появился в журнале, программа не запустилась'; exit 1 }

Start-Sleep -Seconds 5   # the island draws its first frames and reads the photo
$seen = Get-LogSince $since

Write-Host ''
Write-Host ('START: есть, процессов FusionDesk: ' + @(Get-Process -Name FusionDesk -ErrorAction SilentlyContinue).Count)
if ($seen.ContainsKey('SETTINGS')) { Write-Host ('Настройки: ' + $seen['SETTINGS']) } else { Write-Host 'Настройки: строки SETTINGS нет' }
$bad = @('LOOK', 'UI', 'FATAL') | Where-Object { $seen.ContainsKey($_) }
if ($bad) { Write-Host ('ОШИБКИ после запуска: ' + ($bad -join ', ') + ' (смотрите журнал)') } else { Write-Host 'Ошибок после запуска нет' }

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
Write-Host ('Снимок островка: ' + $shot)
Write-Host 'РЕЗУЛЬТАТ: запуск проверен, снимок смотрите глазами.'
