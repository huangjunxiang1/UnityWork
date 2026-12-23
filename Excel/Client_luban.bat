@echo off
setlocal DisableDelayedExpansion
for %%D in ("%~dp0.") do set "repo=%%~fD"
:findRepo
if exist "%repo%\Repository.config" goto readPaths
for %%D in ("%repo%\..") do (
    if /i "%%~fD"=="%repo%" (echo Repository.config not found. 1>&2 & exit /b 1)
    set "repo=%%~fD"
)
goto findRepo
:readPaths
set "Repo_Client="
set "ModuleScanExclude="
set "Repo_Tools="
for /f "usebackq eol=# tokens=1,* delims==" %%K in ("%repo%\Repository.config") do (
    if "%%K"=="ModuleScanExclude" set "ModuleScanExclude=%%L"
    if "%%K"=="Client" if not "%%L"=="" for %%P in ("%repo%\%%L") do set "Repo_Client=%%~fP"
    if "%%K"=="Tools" if not "%%L"=="" for %%P in ("%repo%\%%L") do set "Repo_Tools=%%~fP"
)
if not defined Repo_Client (echo Missing Client in Repository.config 1>&2 & exit /b 1)
if not defined Repo_Tools (echo Missing Tools in Repository.config 1>&2 & exit /b 1)
set "LUBAN_MODULE="
for /d %%R in ("%Repo_Client%\Assets\*" "%Repo_Client%\Packages\*") do (
    set "skip="
    if defined ModuleScanExclude for %%E in ("%ModuleScanExclude:,=","%") do (
        if /i "%%~fR"=="%Repo_Client%\Assets\%%~E" set "skip=1"
    )
    if not defined skip (
        call :scan "%%~fR"
        if errorlevel 1 exit /b 1
    )
)
if not defined LUBAN_MODULE (echo Luban module not found in "%Repo_Client%" 1>&2 & exit /b 1)
set "EXPORT=%~dp0ps\Client_luban.ps1"

rem Shared Luban settings
set "LUBAN_DLL=%Repo_Tools%\Luban\Luban.dll"
set "LUBAN_CONFIG=%~dp0Client_luban.conf"
set "LUBAN_CODE_FORMAT=cs-bin"
set "LUBAN_DATA_FORMAT=bin"
set "LUBAN_VECTOR_SCHEMA=%~dp0Defines\builtin.xml"

rem Native tables
set "NATIVE_TARGET=clientNative"
set "NATIVE_TEMPLATE=%~dp0Client_Templates_Native"
set "NATIVE_CODE=%LUBAN_MODULE%\runtime\main\_Gen\Luban.cs"
set "TABLE_DATA=%LUBAN_MODULE%\assets\raw"

rem Client tables and localization validation
set "CLIENT_TARGET=client"
set "CLIENT_CODE=%LUBAN_MODULE%\runtime\hotfix\_Gen\Luban.cs"
set "CLIENT_STRICT=-Strict"
set "CLIENT_TEXT_FILE=%~dp0l10n\text.csv"
set "LUBAN_TEXT_PROVIDER=default"
set "LUBAN_TEXT_KEY=key"

powershell -NoProfile -ExecutionPolicy Bypass -File "%EXPORT%" -Target "%NATIVE_TARGET%" ^
    -OutputFile "%NATIVE_CODE%" -DataDir "%TABLE_DATA%" -DataPrefix "Native_" -NativeTemplate "%NATIVE_TEMPLATE%"
if errorlevel 1 goto finish

powershell -NoProfile -ExecutionPolicy Bypass -File "%EXPORT%" -Target "%CLIENT_TARGET%" ^
    -OutputFile "%CLIENT_CODE%" -DataDir "%TABLE_DATA%" -DataPrefix "Bytes_" -TextFile "%CLIENT_TEXT_FILE%" %CLIENT_STRICT%

:finish
set "result=%errorlevel%"
pause
exit /b %result%

:scan
if /i "%~nx1"=="Luban" if exist "%~1\module.json" (
    if defined LUBAN_MODULE (echo Duplicate Luban module 1>&2 & exit /b 1)
    set "LUBAN_MODULE=%~1"
)
for /d /r "%~1" %%D in (Luban*) do if /i "%%~nxD"=="Luban" if exist "%%D\module.json" (
    if defined LUBAN_MODULE (echo Duplicate Luban module 1>&2 & exit /b 1)
    set "LUBAN_MODULE=%%D"
)
exit /b 0
