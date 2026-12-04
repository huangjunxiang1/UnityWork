@echo off
setlocal

set "MAIN_PROTO=%~dp0main"
set "MAIN_OUTPUT=%~dp0..\Client\Client\Assets\Code\Main\_Gen\pb.cs"
set "HOT_PROTO=%~dp0hot"
set "HOT_OUTPUT=%~dp0..\Client\Client\Assets\Code\HotFix\_Gen\pb.cs"

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0pb_cs.ps1" -ProtoDir "%MAIN_PROTO%" -OutputFile "%MAIN_OUTPUT%"
set "mainResult=%errorlevel%"

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0pb_cs.ps1" -ProtoDir "%HOT_PROTO%" -OutputFile "%HOT_OUTPUT%"
set "hotResult=%errorlevel%"

pause
if not "%mainResult%"=="0" exit /b %mainResult%
exit /b %hotResult%
