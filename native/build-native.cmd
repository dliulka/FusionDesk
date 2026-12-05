@echo off
rem Builds FusionTap.dll (x64) with Visual Studio's C++ compiler.
setlocal
set VCVARS=C:\Program Files\Microsoft Visual Studio\18\Insiders\VC\Auxiliary\Build\vcvars64.bat
call "%VCVARS%" >nul || exit /b 1
cd /d "%~dp0"
if not exist ..\bin mkdir ..\bin
if not exist obj mkdir obj
cl /nologo /std:c++20 /EHsc /O2 /MT /W3 /permissive- /guard:cf /Foobj\ FusionTap.cpp /LD /link /DEF:FusionTap.def /GUARD:CF /OUT:..\bin\FusionTap.dll /IMPLIB:obj\FusionTap.lib windowsapp.lib ole32.lib oleaut32.lib advapi32.lib user32.lib
