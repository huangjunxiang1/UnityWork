@echo off
setlocal DisableDelayedExpansion
pushd "%~dp0" || goto startFailed
call :run
set "result=%errorlevel%"
popd
goto finish

:startFailed
set "result=1"
:finish
if not "%result%"=="0" echo [ERROR] %~nx0 failed with exit code %result%. 1>&2
if /i not "%~1"=="--no-pause" pause
exit /b %result%

:run
for %%D in ("%~dp0.") do set "repo=%%~fD"
:findRepo
if exist "%repo%\Repository.config" goto readPaths
for %%D in ("%repo%\..") do (
    if /i "%%~fD"=="%repo%" (echo Repository.config not found. 1>&2 & exit /b 1)
    set "repo=%%~fD"
)
goto findRepo
:readPaths
set "Repo_Tools="
for /f "usebackq eol=# tokens=1,* delims==" %%K in ("%repo%\Repository.config") do (
    if "%%K"=="Tools" if not "%%L"=="" for %%P in ("%repo%\%%L") do set "Repo_Tools=%%~fP"
)
if not defined Repo_Tools (echo Missing Tools in Repository.config 1>&2 & exit /b 1)
set "type=CombineLanguage"
set "excelPath=%~dp0"
set "toolDir=%Repo_Tools%\ExcelToDB"
set "dotnetExe="
for /f "usebackq delims=" %%D in (`powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%toolDir%\EnsureEnvironment.ps1"`) do set "dotnetExe=%%D"
if not defined dotnetExe (echo Environment check failed. 1>&2 & exit /b 1)

"%dotnetExe%" publish "%toolDir%\ExcelToDB\ExcelToDB.csproj" -c Release --nologo
if not "%errorlevel%"=="0" exit /b %errorlevel%
"%dotnetExe%" "%toolDir%\bin\ExcelToDB.dll"
exit /b %errorlevel%
