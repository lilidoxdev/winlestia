@echo off
call "%~dp0..\..\tools\init-msvc.cmd"
if errorlevel 1 exit /b %errorlevel%
cl /nologo /std:c++17 /EHsc /O2 /MT /DUNICODE /D_UNICODE "%~dp0TaskbarRescue.cpp" /Fo"%~dp0TaskbarRescue.obj" /Fe:"%~dp0RETABLIR_BARRE_WINDOWS.exe" /link /SUBSYSTEM:WINDOWS user32.lib shell32.lib
exit /b %errorlevel%
