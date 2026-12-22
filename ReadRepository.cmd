@echo off
for %%K in (Client Tools Excel PB) do set "Repo_%%K="
for /f "usebackq eol=# tokens=1,* delims==" %%K in ("%~dp0Repository.config") do (
    for %%N in (Client Tools Excel PB) do if "%%K"=="%%N" if not "%%L"=="" set "Repo_%%N=%%L"
)
for %%K in (Client Tools Excel PB) do if not defined Repo_%%K (
    echo Missing %%K in "%~dp0Repository.config" 1>&2
    exit /b 1
)
for %%K in (Client Tools Excel PB) do call :resolve %%K "%~dp0"
if "%~1"=="" exit /b 0
set "Repo_Module="
for /d %%R in ("%Repo_Client%\Assets\*") do (
    if /i not "%%~nxR"=="ShareAssets" if /i not "%%~nxR"=="Art" if /i not "%%~nxR"=="StreamingAssets" (
        call :scan "%%R" "%~1"
        if errorlevel 1 exit /b 1
    )
)
if exist "%Repo_Client%\Packages\shit.modules\" (
    call :scan "%Repo_Client%\Packages\shit.modules" "%~1"
    if errorlevel 1 exit /b 1
)
if not defined Repo_Module (echo Module %~1 not found in "%Repo_Client%" 1>&2 & exit /b 1)
exit /b 0
:resolve
call set "relative=%%Repo_%1%%"
for %%D in ("%~2%relative%") do set "Repo_%1=%%~fD"
exit /b 0
:scan
if /i "%~nx1"=="%~2" if exist "%~1\module.json" (
    if defined Repo_Module (echo Duplicate module %~2 1>&2 & exit /b 1)
    set "Repo_Module=%~1"
)
for /d /r "%~1" %%D in (%~2*) do if /i "%%~nxD"=="%~2" if exist "%%D\module.json" (
    if defined Repo_Module (echo Duplicate module %~2 1>&2 & exit /b 1)
    set "Repo_Module=%%D"
)
exit /b 0
