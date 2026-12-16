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
call "%repo%\ReadRepository.cmd" Protobuf
if errorlevel 1 exit /b 1

set "PB_MODULE=%Repo_Module%"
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
