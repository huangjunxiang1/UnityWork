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
for /f "usebackq eol=# tokens=1,* delims==" %%K in ("%repo%\Repository.config") do (
    if "%%K"=="ModuleScanExclude" set "ModuleScanExclude=%%L"
    if "%%K"=="Client" if not "%%L"=="" for %%P in ("%repo%\%%L") do set "Repo_Client=%%~fP"
)
if not defined Repo_Client (echo Missing Client in Repository.config 1>&2 & exit /b 1)
set "PB_MODULE="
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
if not defined PB_MODULE (echo Protobuf module not found in "%Repo_Client%" 1>&2 & exit /b 1)
set "MAIN_PROTO=%~dp0main"
set "MAIN_OUTPUT=%PB_MODULE%\runtime\main\_Gen\pb.cs"
set "HOT_PROTO=%~dp0hot"
set "HOT_OUTPUT=%PB_MODULE%\runtime\hotfix\_Gen\pb.cs"

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0pb_cs.ps1" -ProtoDir "%MAIN_PROTO%" -OutputFile "%MAIN_OUTPUT%"
set "mainResult=%errorlevel%"

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0pb_cs.ps1" -ProtoDir "%HOT_PROTO%" -OutputFile "%HOT_OUTPUT%"
set "hotResult=%errorlevel%"

pause
if not "%mainResult%"=="0" exit /b %mainResult%
exit /b %hotResult%

:scan
if /i "%~nx1"=="Protobuf" if exist "%~1\module.json" (
    if defined PB_MODULE (echo Duplicate Protobuf module 1>&2 & exit /b 1)
    set "PB_MODULE=%~1"
)
for /d /r "%~1" %%D in (Protobuf*) do if /i "%%~nxD"=="Protobuf" if exist "%%D\module.json" (
    if defined PB_MODULE (echo Duplicate Protobuf module 1>&2 & exit /b 1)
    set "PB_MODULE=%%D"
)
exit /b 0
