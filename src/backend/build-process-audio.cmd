@echo off
call "%~dp0..\..\tools\init-msvc.cmd"
if errorlevel 1 exit /b %errorlevel%
if not exist "%~dp0native" mkdir "%~dp0native"
cl /nologo /std:c++20 /EHsc /MT /O2 /utf-8 /LD "%~dp0ProcessAudio.cpp" /Fo"%~dp0ProcessAudio.obj" /Fe"%~dp0native\ProcessAudio.dll" /link mmdevapi.lib ole32.lib
exit /b %errorlevel%
