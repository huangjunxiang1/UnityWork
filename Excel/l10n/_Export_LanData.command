#!/bin/sh
set -eu
type=ExcelToLanguage
excelPath=$(CDPATH= cd -P -- "$(dirname "$0")" && pwd)
client=$excelPath/../../Client
assetsPath=$client/Client/Assets/Game/Core/Localization/assets/raw
export type excelPath assetsPath
toolDir=$client/Tools/ExcelToDB

dotnet publish "$toolDir/ExcelToDB/ExcelToDB.csproj" -c Release --nologo
exec dotnet "$toolDir/bin/ExcelToDB.dll"
