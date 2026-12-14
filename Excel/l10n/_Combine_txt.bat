@echo off
setlocal DisableDelayedExpansion
set "type=CombineLanguage"
set "excelPath=%~dp0"
set "client=%~dp0..\..\Client"
set "toolDir=%client%\Tools\ExcelToDB"

dotnet publish "%toolDir%\ExcelToDB\ExcelToDB.csproj" -c Release --nologo
if errorlevel 1 exit /b %errorlevel%
dotnet "%toolDir%\bin\ExcelToDB.dll"
exit /b %errorlevel%
