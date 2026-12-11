@echo off
setlocal DisableDelayedExpansion
set "type=ExcelToLanguage"
set "excelPath=%~dp0"
set "client=%~dp0..\..\Client"
set "assetsPath=%client%\Client\Assets\Res\Config\raw\Tabs\Lan"

set "arch=%PROCESSOR_ARCHITECTURE%"
if defined PROCESSOR_ARCHITEW6432 set "arch=%PROCESSOR_ARCHITEW6432%"
rem An emulated x64 shell on ARM64 can report AMD64 for its own architecture.
if not defined PROCESSOR_ARCHITEW6432 if /i "%arch%"=="AMD64" (
    for /f "tokens=3" %%A in ('%SystemRoot%\System32\reg.exe query "HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Environment" /v PROCESSOR_ARCHITECTURE 2^>nul') do if /i "%%A"=="ARM64" set "arch=ARM64"
)
set "rid="
if /i "%arch%"=="AMD64" set "rid=win-x64"
if /i "%arch%"=="ARM64" set "rid=win-arm64"
if /i "%arch%"=="x86" set "rid=win-x86"

set "result=1"
if not defined rid (
    >&2 echo ExcelToDB does not support Windows architecture "%arch%".
    goto finish
)
set "tool=%client%\Tools\ExcelToDB\publish\%rid%\ExcelToDB.exe"
if not exist "%tool%" (
    >&2 echo ExcelToDB executable missing "%tool%".
    goto finish
)
"%tool%" false
set "result=%errorlevel%"

:finish
pause
exit /b %result%
