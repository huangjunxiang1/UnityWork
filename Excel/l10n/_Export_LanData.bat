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
if exist "%repo%\.git" goto readPaths
if exist "%repo%\.svn\" goto readPaths
for %%D in ("%repo%\..") do (
    if /i "%%~fD"=="%repo%" (echo Git/SVN root not found. 1>&2 & exit /b 1)
    set "repo=%%~fD"
)
goto findRepo
:readPaths
call "%repo%\ReadRepository.cmd" Localization
if errorlevel 1 exit /b 1
set "type=ExcelToLanguage"
set "excelPath=%~dp0"
set "assetsPath=%Repo_Module%\assets\raw"
set "toolDir=%Repo_Tools%\ExcelToDB"

dotnet publish "%toolDir%\ExcelToDB\ExcelToDB.csproj" -c Release --nologo "-p:LocalizationDir=%Repo_Module%"
if not "%errorlevel%"=="0" exit /b %errorlevel%
dotnet "%toolDir%\bin\ExcelToDB.dll"
exit /b %errorlevel%
