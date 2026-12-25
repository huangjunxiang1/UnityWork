@echo off
setlocal DisableDelayedExpansion
pushd "%~dp0" || exit /b 1

rem ========== PUBLISH SETTINGS (Windows + macOS) ==========
call :readRepository
rem GameMode is passed to the game as --game-mode. OverrideUrl replaces the full URL.

set "GameMode.test=test"
set "UpdaterUrl.test=%RepoUrl%/origin/%GameMode.test%/bootstrap.json"
set "OverrideUrl.test="
if defined OverrideUrl.test set "UpdaterUrl.test=%OverrideUrl.test%"

set "GameMode.publish=publish"
set "UpdaterUrl.publish=%RepoUrl%/origin/%GameMode.publish%/bootstrap.json"
set "OverrideUrl.publish="
if defined OverrideUrl.publish set "UpdaterUrl.publish=%OverrideUrl.publish%"
rem ========== END SETTINGS ==========

call :publish
set "result=%errorlevel%"
popd
if not "%result%"=="0" echo [ERROR] Updater publish failed. 1>&2
if /i not "%~1"=="--no-pause" pause
exit /b %result%

:publish
call :findSdk
if defined sdk goto build
where winget.exe >nul 2>&1
if errorlevel 1 (
    echo Install WinGet from https://aka.ms/getwinget or install .NET 11 SDK. 1>&2
    exit /b 1
)
echo Installing Microsoft .NET 11 SDK ...
winget.exe install --id Microsoft.DotNet.SDK.11 --exact --source winget --accept-source-agreements --accept-package-agreements
for /f "delims=" %%P in ('powershell.exe -NoProfile -Command "[Environment]::GetEnvironmentVariable('Path','Machine') + ';' + [Environment]::GetEnvironmentVariable('Path','User')"') do set "PATH=%%P;%PATH%"
call :findSdk
if not defined sdk (
    echo .NET 11 SDK unavailable. Check the installer output. 1>&2
    exit /b 1
)
:build
if not exist "Keys\public.xml" (
    echo Missing Keys\public.xml. Copy the trusted release public key before publishing. 1>&2
    exit /b 1
)
set "profiles=Project\Properties\PublishProfiles"
if not exist "%profiles%\*.pubxml" exit /b 1
for /f "tokens=1,* delims==" %%K in ('set UpdaterUrl.') do (
    set "BootstrapUrl=%%L"
    for /f "tokens=1,* delims=." %%A in ("%%K") do call :target "%%B" || exit /b 1
)
exit /b 0

:target
set "UpdaterProfileName=%~1"
set "BuildFlavor="
for /f "tokens=1,* delims==" %%A in ('set GameMode.%~1 2^>nul') do if /i "%%A"=="GameMode.%~1" set "BuildFlavor=%%B"
if not defined BuildFlavor (
    echo Missing GameMode.%~1 1>&2
    exit /b 1
)
if /i "%BootstrapUrl:~0,7%"=="http://" goto publishTarget
if /i "%BootstrapUrl:~0,8%"=="https://" goto publishTarget
echo Check Repository.config or UpdaterUrl.%UpdaterProfileName%. 1>&2
exit /b 1
:publishTarget
echo Publishing %UpdaterProfileName% ...
for %%F in ("%profiles%\*.pubxml") do (
    "%sdk%" publish "Project\Updater.csproj" -c Release "-p:PublishProfile=%%~nF" -o "bin\%UpdaterProfileName%\%%~nF" --nologo
    if errorlevel 1 exit /b 1
    echo [OK] %%~nF
)
exit /b 0

:readRepository
for /f "tokens=1 delims==" %%K in ('set UpdaterUrl. 2^>nul') do set "%%K="
set "RepoUrl="
set "LanIP="
set "DownloadPort="
set "root=%CD%"
:findConfig
if exist "%root%\Repository.config" goto readConfig
for %%D in ("%root%\..") do set "parent=%%~fD"
if "%parent%"=="%root%" exit /b 1
set "root=%parent%"
goto findConfig

:readConfig
for /f "usebackq tokens=1,2 delims== " %%K in ("%root%\Repository.config") do (
    if "%%K"=="LanIP" set "LanIP=%%L"
    if "%%K"=="DownloadPort" set "DownloadPort=%%L"
)
if defined LanIP if defined DownloadPort set "RepoUrl=http://%LanIP%:%DownloadPort%"
exit /b 0

:findSdk
set "sdk="
for /f "delims=" %%D in ('where dotnet.exe 2^>nul') do (
    "%%D" --list-sdks | findstr /r /b "11\.0\.[0-9][0-9]* " >nul
    if not errorlevel 1 (
        set "sdk=%%D"
        exit /b 0
    )
)
exit /b 1
