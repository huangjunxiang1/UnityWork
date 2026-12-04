@echo off
setlocal
set "ASSETS=%~dp0..\Client\Client\Assets"
set "EXPORT=%~dp0ps\Client_luban.ps1"

powershell -NoProfile -ExecutionPolicy Bypass -File "%EXPORT%" -Target clientNative -OutputFile "%ASSETS%\Code\Main\_Gen\Luban.cs" -DataDir "%ASSETS%\Res\Config\raw\Tabs\Native"
if errorlevel 1 goto finish

powershell -NoProfile -ExecutionPolicy Bypass -File "%EXPORT%" -Target client -OutputFile "%ASSETS%\Code\HotFix\_Gen\Luban.cs" -DataDir "%ASSETS%\Res\Config\raw\Tabs\Bytes"

:finish
set "result=%errorlevel%"
pause
exit /b %result%
