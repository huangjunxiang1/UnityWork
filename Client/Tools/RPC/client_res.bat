@echo off
setlocal DisableDelayedExpansion
rem A copied launcher such as BuildRes.bat reads BuildRes.json in the json folder.
set "UNITY_BUILD_CLIENT=%~dp0json\%~n0.json"
if not exist "%UNITY_BUILD_CLIENT%" if /i "%~n0"=="client" set "UNITY_BUILD_CLIENT=%~dp0json\client_res.json"
set "rpcMenuConfig="
if "%~1"=="" set "rpcMenuConfig=%UNITY_BUILD_CLIENT%"
if "%~2"=="" if /i "%~x1"==".json" set "rpcMenuConfig=%~f1"

rem Prefer the normal PowerShell installation. The local Codex runtime is an optional fallback.
for %%P in (pwsh.exe) do set "rpcPwsh=%%~$PATH:P"
if defined rpcPwsh goto run
set "rpcPwsh=%ProgramFiles%\PowerShell\7\pwsh.exe"
if exist "%rpcPwsh%" goto run
for /f "delims=" %%P in ('powershell.exe -NoProfile -NonInteractive -Command "$pkg = Get-AppxPackage -Name OpenAI.CodexPrimaryRuntime* -ErrorAction SilentlyContinue | Sort-Object Version -Descending | Select-Object -First 1; if ($pkg) { Join-Path $pkg.InstallLocation 'dependencies\native\powershell\pwsh.exe' }"') do set "rpcPwsh=%%P"
if exist "%rpcPwsh%" goto run
echo PowerShell 7 ^(pwsh.exe^) was not found. Install Microsoft.PowerShell or add pwsh.exe to PATH. 1>&2
if defined rpcMenuConfig pause
exit /b 1

:run
if not defined rpcMenuConfig goto runWithArgs
"%rpcPwsh%" -NoProfile -File "%~dp0ps1\client.ps1" -Config "%rpcMenuConfig%" -Menu
exit /b %errorlevel%
:runWithArgs
"%rpcPwsh%" -NoProfile -File "%~dp0ps1\client.ps1" %*
exit /b %errorlevel%
