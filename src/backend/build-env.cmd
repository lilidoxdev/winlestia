@echo off
rem Charge l'environnement MSVC x64 si cl.exe n'est pas deja dans le PATH (installation trouvee par vswhere).
where cl >nul 2>&1 && exit /b 0
set "VSW=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
set "VSDIR="
if exist "%VSW%" for /f "usebackq delims=" %%i in (`"%VSW%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VSDIR=%%i"
if not defined VSDIR (echo Outils MSVC introuvables.& exit /b 1)
call "%VSDIR%\VC\Auxiliary\Build\vcvars64.bat" >nul
exit /b %errorlevel%
