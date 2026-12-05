@echo off
set "WL_EXE=%~dp0..\Glass-v5\Winlestia.exe"
if not exist "%WL_EXE%" set "WL_EXE=%~dp0..\Glass-v5\Panneaux.Glass.exe"
start "" "%WL_EXE%" --qt-shell --show
