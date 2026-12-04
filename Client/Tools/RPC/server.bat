@echo off
setlocal DisableDelayedExpansion
set "UNITY_RPC_SERVER_CONSOLE="
if "%~1"=="" set "UNITY_RPC_SERVER_CONSOLE=1"

:launch
rem Prefer the normal PowerShell installation. The local Codex runtime is an optional fallback.
for %%P in (pwsh.exe) do set "rpcPwsh=%%~$PATH:P"
if defined rpcPwsh goto run
set "rpcPwsh=%ProgramFiles%\PowerShell\7\pwsh.exe"
if exist "%rpcPwsh%" goto run
for /f "delims=" %%P in ('powershell.exe -NoProfile -NonInteractive -Command "$pkg = Get-AppxPackage -Name OpenAI.CodexPrimaryRuntime* -ErrorAction SilentlyContinue | Sort-Object Version -Descending | Select-Object -First 1; if ($pkg) { Join-Path $pkg.InstallLocation 'dependencies\native\powershell\pwsh.exe' }"') do set "rpcPwsh=%%P"
if exist "%rpcPwsh%" goto run
echo PowerShell 7 ^(pwsh.exe^) was not found. Install Microsoft.PowerShell or add pwsh.exe to PATH. 1>&2
set "rpcExit=1"
goto finish

:run
"%rpcPwsh%" -NoProfile -File "%~dp0ps1\Start-RpcServer.ps1" %*
set "rpcExit=%errorlevel%"

:finish
if not defined UNITY_RPC_SERVER_CONSOLE exit /b %rpcExit%
echo.
choice /c RQ /n /m "[R] Restart server    [Q] Close window: "
if "%errorlevel%"=="1" goto launch
exit /b %rpcExit%
