<#
  Удаляет FusionDesk с этого компьютера и возвращает Windows то, что программа изменила.

  Запуск: двойной щелчок по "Uninstall FusionDesk.cmd" (он лежит рядом с этим файлом)
  или из PowerShell:  powershell -NoProfile -ExecutionPolicy Bypass -File uninstall.ps1 [-DryRun] [-Yes] [-NoBackup]

    -DryRun      только показать, что будет сделано; ничего не менять
    -Yes         не задавать вопросов
    -NoBackup    не сохранять настройки и фото в архив перед удалением
    -InstallDir  папка программы (по умолчанию %LOCALAPPDATA%\FusionDesk)
    -DataDir     папка настроек (по умолчанию %APPDATA%\FusionDesk)
    -BackupTo    куда положить архив с настройками и фото (по умолчанию рабочий стол)

  Что FusionDesk меняет и что делает этот скрипт:
    задачи "FusionDesk" и "FusionDesk watchdog"        удаляются первыми, чтобы ничего не запустило программу снова
    FusionDesk.exe                                      закрывается
    панель задач Windows, которую FusionDesk прячет      показывается снова, рабочая область возвращается (bar.wa)
    цвет панели задач, который задавал FusionDesk        сбрасывается к обычному виду
    запись автозапуска в реестре (старые версии)         удаляется
    раздел реестра HKCU\Software\FusionDesk              удаляется
    папки программы, настроек и копий                    удаляются (после архива, если не -NoBackup)
    остатки установщика во временной папке               удаляются
  Папка с исходным кодом этим скриптом не трогается.
#>
param(
    [switch]$DryRun,
    [switch]$Yes,
    [switch]$NoBackup,
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'FusionDesk'),
    [string]$DataDir = (Join-Path $env:APPDATA 'FusionDesk'),
    [string]$BackupTo = [Environment]::GetFolderPath('Desktop')
)

$ErrorActionPreference = 'Continue'
$ProcessName = 'FusionDesk'
$TaskNames = @('FusionDesk watchdog', 'FusionDesk')
$RunKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$ApprovedKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run'
$AppKey = 'HKCU:\Software\FusionDesk'
$AutostartName = 'FusionDesk'
$TempPattern = 'FusionDeskSetup*'
$BackupDir = Join-Path $InstallDir 'backup'
$problems = 0

function Get-TaskExists([string]$name) {
    & schtasks.exe /Query /TN $name *> $null
    return ($LASTEXITCODE -eq 0)
}

# The work area that FusionDesk saved before it hid the taskbar (settings key bar.wa = left,top,right,bottom).
function Get-SavedWorkArea {
    $file = Join-Path $DataDir 'settings.ini'
    if (-not (Test-Path -LiteralPath $file)) { $file = Join-Path $BackupDir 'settings.ini' }
    if (-not (Test-Path -LiteralPath $file)) { return $null }
    foreach ($line in [IO.File]::ReadAllLines($file, [Text.Encoding]::UTF8)) {
        if ($line -match '^\s*bar\.wa\s*=\s*(-?\d+),(-?\d+),(-?\d+),(-?\d+)\s*$') {
            $r = @([int]$matches[1], [int]$matches[2], [int]$matches[3], [int]$matches[4])
            if ($r[2] -gt $r[0] -and $r[3] -gt $r[1]) { return $r }
            return $null
        }
    }
    return $null
}

# The taskbar functions (C#, compiled once per run).
function Add-ShellHelper {
    if ('FdShell' -as [type]) { return }
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public static class FdShell
{
    delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct AccentPolicy { public int State; public int Flags; public uint Color; public int AnimationId; }

    [StructLayout(LayoutKind.Sequential)]
    struct WcaData { public int Attribute; public IntPtr Data; public int SizeOfData; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WcaData data);
    [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfo(uint action, uint param, ref RECT rect, uint winIni);

    // The taskbar windows: the main one and one per extra monitor.
    public static List<IntPtr> Bars()
    {
        var list = new List<IntPtr>();
        IntPtr main = FindWindow("Shell_TrayWnd", null);
        if (main != IntPtr.Zero) list.Add(main);
        EnumWindows(delegate (IntPtr h, IntPtr l)
        {
            var sb = new StringBuilder(128);
            GetClassName(h, sb, sb.Capacity);
            if (sb.ToString() == "Shell_SecondaryTrayWnd") list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static void Show(IntPtr hwnd) { ShowWindow(hwnd, 5); }   // SW_SHOW

    // The call that FusionDesk makes when it stops: accent state 0 is the normal taskbar look.
    public static void NormalLook(IntPtr hwnd)
    {
        var accent = new AccentPolicy { State = 0, Flags = 0, Color = 0, AnimationId = 0 };
        int size = Marshal.SizeOf(typeof(AccentPolicy));
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new WcaData { Attribute = 19, Data = ptr, SizeOfData = size };   // WCA_ACCENT_POLICY
            SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally { Marshal.FreeHGlobal(ptr); }
    }

    public static bool SetWorkArea(int left, int top, int right, int bottom)
    {
        var rc = new RECT { Left = left, Top = top, Right = right, Bottom = bottom };
        return SystemParametersInfo(0x002F, 0, ref rc, 0x0002);   // SPI_SETWORKAREA, SPIF_SENDCHANGE
    }
}
'@
}

# 1. What is there now. Nothing is changed in this part.
$tasks = @($TaskNames | Where-Object { Get-TaskExists $_ })
$procs = @(Get-Process -Name $ProcessName -ErrorAction SilentlyContinue)
$bars = @()
$shellNote = ''
try { Add-ShellHelper; $bars = @([FdShell]::Bars()) } catch { $shellNote = ' (' + $_.Exception.Message + ')' }
$workArea = Get-SavedWorkArea
$runEntry = $null -ne (Get-ItemProperty -Path $RunKey -Name $AutostartName -ErrorAction SilentlyContinue)
$approvedEntry = $null -ne (Get-ItemProperty -Path $ApprovedKey -Name $AutostartName -ErrorAction SilentlyContinue)
$appKeyExists = Test-Path -LiteralPath $AppKey
$folders = @()
foreach ($d in @($InstallDir, $DataDir, $BackupDir)) {
    if (-not (Test-Path -LiteralPath $d)) { continue }
    # a copy inside the program folder goes away together with that folder
    if ($d -ne $InstallDir -and $d.StartsWith($InstallDir.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) { continue }
    if ($folders -notcontains $d) { $folders += $d }
}
$tempItems = @(Get-ChildItem -LiteralPath $env:TEMP -Filter $TempPattern -Force -ErrorAction SilentlyContinue)
$hasData = (Test-Path -LiteralPath $DataDir) -or (Test-Path -LiteralPath $BackupDir)
$zipPath = Join-Path $BackupTo ('FusionDesk-backup-' + (Get-Date -Format 'yyyy-MM-dd_HH-mm-ss') + '.zip')

Write-Output 'FusionDesk: что найдено сейчас'
Write-Output ('  задачи автозапуска:                 ' + $(if ($tasks.Count) { $tasks -join ', ' } else { 'нет' }))
Write-Output ('  запущенный FusionDesk:              ' + $procs.Count + ' процесс(ов)')
Write-Output ('  окна панели задач Windows:          ' + $bars.Count + $shellNote)
Write-Output ('  сохранённая рабочая область:        ' + $(if ($workArea) { $workArea -join ', ' } else { 'нет' }))
Write-Output ('  запись автозапуска в реестре:       ' + $(if ($runEntry -or $approvedEntry) { 'есть' } else { 'нет' }))
Write-Output ('  раздел реестра HKCU\Software\FusionDesk: ' + $(if ($appKeyExists) { 'есть' } else { 'нет' }))
Write-Output ('  папки:                              ' + $(if ($folders.Count) { $folders -join '; ' } else { 'нет' }))
Write-Output ('  остатки установщика в TEMP:         ' + $tempItems.Count)
if ($NoBackup) { Write-Output 'Копия настроек не нужна (-NoBackup).' }
elseif ($hasData) { Write-Output ('Настройки и фото будут сохранены в архив: ' + $zipPath) }
else { Write-Output 'Настроек и фото нет, копировать нечего.' }

if ($DryRun) { Write-Output ''; Write-Output 'Режим -DryRun: ничего не изменено.'; exit 0 }

# 2. Questions
if (-not $Yes) {
    $answer = Read-Host 'Удалить FusionDesk и вернуть Windows как было? (д/н)'
    if ($answer -notmatch '^\s*(д|да|y|yes)\s*$') { Write-Output 'Отменено. Ничего не изменено.'; exit 0 }
    if ($hasData -and -not $NoBackup) {
        $keep = Read-Host 'Сохранить копию настроек и фото в архив на рабочем столе? (д/н)'
        if ($keep -match '^\s*(н|нет|n|no)\s*$') { $NoBackup = $true }
    }
}

# 3. Copy of the settings and photos. If it cannot be made, nothing is deleted.
if (-not $NoBackup -and $hasData) {
    $staging = Join-Path $env:TEMP ('FusionDeskBackup-' + [guid]::NewGuid().ToString('N'))
    try {
        New-Item -ItemType Directory -Force -Path $staging | Out-Null
        if (Test-Path -LiteralPath $DataDir) { Copy-Item -LiteralPath $DataDir -Destination (Join-Path $staging 'settings') -Recurse -Force }
        if (Test-Path -LiteralPath $BackupDir) { Copy-Item -LiteralPath $BackupDir -Destination (Join-Path $staging 'backup') -Recurse -Force }
        New-Item -ItemType Directory -Force -Path $BackupTo | Out-Null
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [IO.Compression.ZipFile]::CreateFromDirectory($staging, $zipPath)
        Write-Output ('Копия сохранена: ' + $zipPath)
    }
    catch {
        Write-Output ('Копию сохранить не удалось (' + $_.Exception.Message + '). Удаление остановлено, ничего не изменено.')
        exit 1
    }
    finally { Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue }
}

# 4. Tasks first, so that nothing starts the program again.
foreach ($t in $tasks) {
    & schtasks.exe /Delete /TN $t /F *> $null
    if ($LASTEXITCODE -eq 0) { Write-Output ('Задача удалена: ' + $t) }
    else { Write-Output ('Задачу не удалось удалить: ' + $t); $problems++ }
}

# 5. Close FusionDesk.
foreach ($p in $procs) {
    try { Stop-Process -Id $p.Id -Force -ErrorAction Stop; Write-Output ('Закрыт процесс ' + $p.Id) }
    catch { Write-Output ('Процесс ' + $p.Id + ' не закрылся: ' + $_.Exception.Message); $problems++ }
}
for ($i = 0; $i -lt 50 -and @(Get-Process -Name $ProcessName -ErrorAction SilentlyContinue).Count -gt 0; $i++) { Start-Sleep -Milliseconds 100 }

# 6. The taskbar and the work area, given back the way FusionDesk gives them back when it exits.
try {
    Add-ShellHelper
    $bars = @([FdShell]::Bars())
    foreach ($h in $bars) { [FdShell]::Show($h); [FdShell]::NormalLook($h) }
    Write-Output ('Панель задач Windows показана, окон: ' + $bars.Count)
}
catch { Write-Output ('Панель задач вернуть не удалось: ' + $_.Exception.Message); $problems++ }
$workArea = Get-SavedWorkArea
if ($workArea) {
    try {
        if ([FdShell]::SetWorkArea($workArea[0], $workArea[1], $workArea[2], $workArea[3])) { Write-Output ('Рабочая область восстановлена: ' + ($workArea -join ', ')) }
        else { Write-Output 'Рабочую область не удалось восстановить. Перезагрузите компьютер: Windows пересчитает её сама.'; $problems++ }
    }
    catch { Write-Output ('Рабочая область: ' + $_.Exception.Message); $problems++ }
}

# 7. Autostart entries of older versions and the registry key.
if ($runEntry) { Remove-ItemProperty -Path $RunKey -Name $AutostartName -ErrorAction SilentlyContinue; Write-Output 'Удалена запись автозапуска в реестре (Run).' }
if ($approvedEntry) { Remove-ItemProperty -Path $ApprovedKey -Name $AutostartName -ErrorAction SilentlyContinue; Write-Output 'Удалена запись StartupApproved.' }
if ($appKeyExists) { Remove-Item -Path $AppKey -Recurse -Force -ErrorAction SilentlyContinue; Write-Output 'Удалён раздел реестра HKCU\Software\FusionDesk.' }

# 8. The program folder, the settings folder and the copies.
foreach ($d in $folders) {
    Remove-Item -LiteralPath $d -Recurse -Force -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $d) { Write-Output ('Не удалось удалить до конца: ' + $d + '. Закройте программы, которые его открыли, и удалите папку вручную.'); $problems++ }
    else { Write-Output ('Папка удалена: ' + $d) }
}

# 9. Leftovers of the installer.
foreach ($item in $tempItems) {
    Remove-Item -LiteralPath $item.FullName -Recurse -Force -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $item.FullName) { Write-Output ('Остаток установщика не удалён: ' + $item.FullName); $problems++ }
    else { Write-Output ('Удалён остаток установщика: ' + $item.Name) }
}

# 10. Check
foreach ($t in $tasks) { if (Get-TaskExists $t) { Write-Output ('Задача осталась: ' + $t); $problems++ } }
if (@(Get-Process -Name $ProcessName -ErrorAction SilentlyContinue).Count -gt 0) { Write-Output 'FusionDesk ещё запущен. Закройте его вручную.'; $problems++ }

Write-Output ''
if ($problems -eq 0) { Write-Output 'Готово: FusionDesk удалён, панель задач Windows возвращена.' }
else { Write-Output ('Готово не полностью, замечаний: ' + $problems + ' (см. строки выше).') }
if (-not $NoBackup -and (Test-Path -LiteralPath $zipPath)) { Write-Output ('Копия настроек и фото: ' + $zipPath + ' (её можно удалить, если не нужна).') }
Write-Output 'Папка с исходным кодом этим скриптом не удаляется.'
if ($problems -eq 0) { exit 0 } else { exit 1 }
