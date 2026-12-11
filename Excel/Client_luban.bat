@echo off
setlocal DisableDelayedExpansion
set "ASSETS=%~dp0..\Client\Client\Assets"
set "EXPORT=%~dp0ps\Client_luban.ps1"

rem Shared Luban settings
set "LUBAN_DLL=%~dp0..\Client\Tools\Luban\Luban.dll"
set "LUBAN_CONFIG=%~dp0Client_luban.conf"
set "LUBAN_CODE_FORMAT=cs-bin"
set "LUBAN_DATA_FORMAT=bin"
set "LUBAN_VECTOR_SCHEMA=%~dp0Defines\builtin.xml"

rem Native tables
set "NATIVE_TARGET=clientNative"
set "NATIVE_TEMPLATE=%~dp0Client_Templates_Native"
set "NATIVE_CODE=%ASSETS%\Code\Main\_Gen\Luban.cs"
set "NATIVE_DATA=%ASSETS%\Res\Config\raw\Tabs\Native"

rem Client tables and localization validation
set "CLIENT_TARGET=client"
set "CLIENT_CODE=%ASSETS%\Code\HotFix\_Gen\Luban.cs"
set "CLIENT_DATA=%ASSETS%\Res\Config\raw\Tabs\Bytes"
set "CLIENT_STRICT=-Strict"
set "CLIENT_TEXT_FILE=%~dp0l10n\text.csv"
set "LUBAN_TEXT_PROVIDER=default"
set "LUBAN_TEXT_KEY=key"

powershell -NoProfile -ExecutionPolicy Bypass -File "%EXPORT%" -Target "%NATIVE_TARGET%" ^
    -OutputFile "%NATIVE_CODE%" -DataDir "%NATIVE_DATA%" -NativeTemplate "%NATIVE_TEMPLATE%"
if errorlevel 1 goto finish

powershell -NoProfile -ExecutionPolicy Bypass -File "%EXPORT%" -Target "%CLIENT_TARGET%" ^
    -OutputFile "%CLIENT_CODE%" -DataDir "%CLIENT_DATA%" -TextFile "%CLIENT_TEXT_FILE%" %CLIENT_STRICT%

:finish
set "result=%errorlevel%"
pause
exit /b %result%
