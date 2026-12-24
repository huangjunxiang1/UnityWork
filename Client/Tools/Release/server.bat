@echo off
setlocal DisableDelayedExpansion
if defined UNITYWORK_SERVICE_CONSOLE goto run
set "UNITYWORK_SERVICE_CONSOLE=1"
start "" /d "%~dp0." "%SystemRoot%\System32\conhost.exe" "%ComSpec%" /d /v:off /c .\%~nx0 %*
if not errorlevel 1 exit /b 0
echo Unable to start the service console.
pause
exit /b 1

:run
set "UNITYWORK_SERVICE_CONSOLE="
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -STA -ExecutionPolicy Bypass -File "%~dp0ServiceWindow.ps1" server %*
set "result=%errorlevel%"
if "%result%"=="0" exit /b 0
echo [ERROR] %~nx0 failed with exit code %result%.
pause
exit /b %result%
