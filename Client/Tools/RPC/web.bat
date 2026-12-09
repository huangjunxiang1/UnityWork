@echo off
setlocal
set "UNITY_RPC_PORT=8088"
title Unity RPC - Web
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0server.ps1" -Web %*
set "rpcExit=%errorlevel%"
powershell.exe -NoProfile -Command "if (-not [Console]::IsInputRedirected -and -not [Console]::IsOutputRedirected) { [void](Read-Host 'Service stopped. Press Enter to close') }"
exit /b %rpcExit%
