<#
  Removes FusionDesk from this computer and gives Windows back what the program changed.

  To run: double-click "Uninstall FusionDesk.cmd" (it lies next to this file),
  or from PowerShell:  powershell -NoProfile -ExecutionPolicy Bypass -File uninstall.ps1 [-DryRun] [-Yes] [-NoBackup]

    -DryRun      only show what would be done; change nothing
    -Yes         do not ask questions
    -NoBackup    do not save the settings and photos to an archive before they are removed
    -InstallDir  the program folder (default %LOCALAPPDATA%\FusionDesk)
    -DataDir     the settings folder (default %APPDATA%\FusionDesk)
    -BackupTo    where to put the archive with the settings and photos (default: the desktop)

  What FusionDesk changes and what this script does:
    tasks "FusionDesk" and "FusionDesk watchdog"        removed first, so nothing starts the program again
    FusionDesk.exe                                      closed
    the Windows taskbar that FusionDesk hides           shown again; the saved work area is restored (bar.wa)
    the taskbar colour that FusionDesk set              reset to the normal look
    the startup entry in the registry (older versions)  removed
    the registry key HKCU\Software\FusionDesk           removed
    the program, settings and backup folders            removed (after the archive, unless -NoBackup)
    installer leftovers in the temporary folder         removed
  This script does not touch the source code folder.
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

Write-Output 'FusionDesk: current state'
Write-Output ('startup tasks:                      ' + $(if ($tasks.Count) { $tasks -join ', ' } else { 'none' }))
Write-Output ('running FusionDesk:                 ' + $procs.Count + ' process(es)')
Write-Output ('Windows taskbar windows:            ' + $bars.Count + $shellNote)
Write-Output ('saved work area:                    ' + $(if ($workArea) { $workArea -join ', ' } else { 'none' }))
Write-Output ('autostart entry in the registry:    ' + $(if ($runEntry -or $approvedEntry) { 'yes' } else { 'none' }))
Write-Output ('  registry key HKCU\Software\FusionDesk: ' + $(if ($appKeyExists) { 'yes' } else { 'none' }))
Write-Output ('folders:                            ' + $(if ($folders.Count) { $folders -join '; ' } else { 'none' }))
Write-Output ('installer leftovers in TEMP:        ' + $tempItems.Count)
if ($NoBackup) { Write-Output 'No copy of the settings is needed (-NoBackup).' }
elseif ($hasData) { Write-Output ('The settings and photos will be saved to the archive: ' + $zipPath) }
else { Write-Output 'There are no settings or photos, so there is nothing to copy.' }

if ($DryRun) { Write-Output ''; Write-Output '-DryRun mode: nothing was changed.'; exit 0 }

# 2. Questions
if (-not $Yes) {
    $answer = Read-Host 'Uninstall FusionDesk and restore Windows as it was? (y/n)'
    if ($answer -notmatch '^\s*(y|yes)\s*$') { Write-Output 'Cancelled. Nothing was changed.'; exit 0 }
    if ($hasData -and -not $NoBackup) {
        $keep = Read-Host 'Keep a copy of the settings and photos in an archive on the desktop? (y/n)'
        if ($keep -match '^\s*(n|no)\s*$') { $NoBackup = $true }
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
        Write-Output ('Copy saved: ' + $zipPath)
    }
    catch {
        Write-Output ('Could not save the copy (' + $_.Exception.Message + '). Removal stopped; nothing was changed.')
        exit 1
    }
    finally { Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue }
}

# 4. Tasks first, so that nothing starts the program again.
foreach ($t in $tasks) {
    & schtasks.exe /Delete /TN $t /F *> $null
    if ($LASTEXITCODE -eq 0) { Write-Output ('Task removed: ' + $t) }
    else { Write-Output ('Could not remove the task: ' + $t); $problems++ }
}

# 5. Close FusionDesk.
foreach ($p in $procs) {
    try { Stop-Process -Id $p.Id -Force -ErrorAction Stop; Write-Output ('Closed process ' + $p.Id) }
    catch { Write-Output ('Process ' + $p.Id + ' did not close: ' + $_.Exception.Message); $problems++ }
}
for ($i = 0; $i -lt 50 -and @(Get-Process -Name $ProcessName -ErrorAction SilentlyContinue).Count -gt 0; $i++) { Start-Sleep -Milliseconds 100 }

# 6. The taskbar and the work area, given back the way FusionDesk gives them back when it exits.
try {
    Add-ShellHelper
    $bars = @([FdShell]::Bars())
    foreach ($h in $bars) { [FdShell]::Show($h); [FdShell]::NormalLook($h) }
    Write-Output ('Windows taskbar is shown again, windows: ' + $bars.Count)
}
catch { Write-Output ('Could not bring back the taskbar: ' + $_.Exception.Message); $problems++ }
$workArea = Get-SavedWorkArea
if ($workArea) {
    try {
        if ([FdShell]::SetWorkArea($workArea[0], $workArea[1], $workArea[2], $workArea[3])) { Write-Output ('Work area restored: ' + ($workArea -join ', ')) }
        else { Write-Output 'Could not restore the work area. Restart the computer: Windows will recalculate it.'; $problems++ }
    }
    catch { Write-Output ('Work area: ' + $_.Exception.Message); $problems++ }
}

# 7. Autostart entries of older versions and the registry key.
if ($runEntry) { Remove-ItemProperty -Path $RunKey -Name $AutostartName -ErrorAction SilentlyContinue; Write-Output 'Removed the autostart entry in the registry (Run).' }
if ($approvedEntry) { Remove-ItemProperty -Path $ApprovedKey -Name $AutostartName -ErrorAction SilentlyContinue; Write-Output 'Removed the StartupApproved entry.' }
if ($appKeyExists) { Remove-Item -Path $AppKey -Recurse -Force -ErrorAction SilentlyContinue; Write-Output 'Removed the registry key HKCU\Software\FusionDesk.' }

# 8. The program folder, the settings folder and the copies.
foreach ($d in $folders) {
    Remove-Item -LiteralPath $d -Recurse -Force -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $d) { Write-Output ('Could not remove completely: ' + $d + '. Close the programs that opened it and delete the folder by hand.'); $problems++ }
    else { Write-Output ('Folder removed: ' + $d) }
}

# 9. Leftovers of the installer.
foreach ($item in $tempItems) {
    Remove-Item -LiteralPath $item.FullName -Recurse -Force -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $item.FullName) { Write-Output ('Installer leftover not removed: ' + $item.FullName); $problems++ }
    else { Write-Output ('Installer leftover removed: ' + $item.Name) }
}

# 10. Check
foreach ($t in $tasks) { if (Get-TaskExists $t) { Write-Output ('Task still exists: ' + $t); $problems++ } }
if (@(Get-Process -Name $ProcessName -ErrorAction SilentlyContinue).Count -gt 0) { Write-Output 'FusionDesk is still running. Close it by hand.'; $problems++ }

Write-Output ''
if ($problems -eq 0) { Write-Output 'Done: FusionDesk is removed and the Windows taskbar is back.' }
else { Write-Output ('Not fully done, remarks: ' + $problems + ' (see the lines above).') }
if (-not $NoBackup -and (Test-Path -LiteralPath $zipPath)) { Write-Output ('Settings and photos copy: ' + $zipPath + ' (you can delete it if you do not need it).') }
Write-Output 'This script does not remove the source code folder.'
if ($problems -eq 0) { exit 0 } else { exit 1 }
