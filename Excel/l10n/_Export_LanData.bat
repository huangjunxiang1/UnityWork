@echo off
setlocal DisableDelayedExpansion
set "type=ExcelToLanguage"
set "excelPath=%~dp0"
set "client=%~dp0..\..\Client"
set "assetsPath=%client%\Client\Assets\Game\Core\Localization\assets\raw"
set "toolDir=%client%\Tools\ExcelToDB"

dotnet publish "%toolDir%\ExcelToDB\ExcelToDB.csproj" -c Release --nologo
if errorlevel 1 exit /b %errorlevel%
dotnet "%toolDir%\bin\ExcelToDB.dll"
exit /b %errorlevel%
