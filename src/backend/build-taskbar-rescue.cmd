@echo off
call "%~dp0build-env.cmd" || exit /b 1
cl /nologo /std:c++17 /EHsc /O2 /MT /DUNICODE /D_UNICODE "%~dp0TaskbarRescue.cpp" /Fo"%~dp0TaskbarRescue.obj" /Fe:"%~dp0RETABLIR_BARRE_WINDOWS.exe" /link /SUBSYSTEM:WINDOWS user32.lib shell32.lib
