@echo off
setlocal DisableDelayedExpansion
for %%D in ("%~dp0.") do set "repo=%%~fD"
:findRepo
if exist "%repo%\.git" goto readPaths
if exist "%repo%\.svn\" goto readPaths
for %%D in ("%repo%\..") do (
    if /i "%%~fD"=="%repo%" (echo Git/SVN root not found. 1>&2 & exit /b 1)
    set "repo=%%~fD"
)
goto findRepo
:readPaths
call "%repo%\ReadRepository.cmd" Luban
if errorlevel 1 exit /b 1
set "LUBAN_MODULE=%Repo_Module%"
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
