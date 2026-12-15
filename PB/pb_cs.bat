@echo off
setlocal

set "PB_MODULE=%~dp0..\Client\Client\Assets\Game\GamePlay\Plugins\Protobuf"
set "MAIN_PROTO=%~dp0main"
set "MAIN_OUTPUT=%PB_MODULE%\runtime\main\_Gen\pb.cs"
set "HOT_PROTO=%~dp0hot"
set "HOT_OUTPUT=%PB_MODULE%\runtime\hotfix\_Gen\pb.cs"

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0pb_cs.ps1" -ProtoDir "%MAIN_PROTO%" -OutputFile "%MAIN_OUTPUT%"
set "mainResult=%errorlevel%"

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0pb_cs.ps1" -ProtoDir "%HOT_PROTO%" -OutputFile "%HOT_OUTPUT%"
set "hotResult=%errorlevel%"

pause
if not "%mainResult%"=="0" exit /b %mainResult%
exit /b %hotResult%
