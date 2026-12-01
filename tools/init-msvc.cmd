@echo off
rem Load the installed x64 MSVC environment without assuming Community or BuildTools edition.
where cl.exe >nul 2>&1
if not errorlevel 1 exit /b 0

set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%VSWHERE%" (
    echo [ERROR] Visual Studio Installer vswhere.exe was not found.
    exit /b 1
)

set "VSINSTALL="
for /f "usebackq tokens=*" %%i in (`"%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VSINSTALL=%%i"
if not defined VSINSTALL (
    echo [ERROR] MSVC x64 tools are not installed. Install the Desktop development with C++ workload.
    exit /b 1
)

call "%VSINSTALL%\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b %errorlevel%
where cl.exe >nul 2>&1
if errorlevel 1 (
    echo [ERROR] cl.exe is still unavailable after vcvars64.bat.
    exit /b 1
)
exit /b 0
