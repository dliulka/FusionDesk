@echo off
rem Removes FusionDesk and gives Windows back what FusionDesk changed.
rem The work is done by uninstall.ps1 in the same folder. Extra arguments go to it: -DryRun, -Yes, -NoBackup.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0uninstall.ps1" %*
echo.
pause
