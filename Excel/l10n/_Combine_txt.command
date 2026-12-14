#!/bin/sh
set -eu
type=CombineLanguage
excelPath=$(CDPATH= cd -P -- "$(dirname "$0")" && pwd)
client=$excelPath/../../Client
export type excelPath
toolDir=$client/Tools/ExcelToDB

dotnet publish "$toolDir/ExcelToDB/ExcelToDB.csproj" -c Release --nologo
exec dotnet "$toolDir/bin/ExcelToDB.dll"
