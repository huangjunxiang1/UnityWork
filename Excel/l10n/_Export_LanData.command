#!/bin/sh
set -eu
type=ExcelToLanguage
excelPath=$(CDPATH= cd -P -- "$(dirname "$0")" && pwd)
repo=$excelPath
while [ ! -e "$repo/.git" ] && [ ! -d "$repo/.svn" ]; do
    [ "$repo" != / ] || { echo "Git/SVN root not found" >&2; exit 1; }
    repo=$(dirname "$repo")
done
read_path() {
    value=$(sed -n "s/^$1=//p" "$repo/Repository.config" | tr -d '\r')
    [ -n "$value" ] || { echo "Missing $1 in $repo/Repository.config" >&2; exit 1; }
    printf '%s/%s\n' "$repo" "$value"
}
assets=$(read_path Client)/Assets
module=$(find "$assets" \( -path "$assets/ShareAssets" -o -path "$assets/Art" -o -path "$assets/StreamingAssets" \) -prune -o \
    -type d -name Localization -exec sh -c 'test -f "$1/module.json"' sh {} \; -print)
case "$module" in
    ''|*'
'*) echo "Expected one Localization module in $assets" >&2; exit 1 ;;
esac
export assetsPath="$module/assets/raw"
export type excelPath
toolDir=$(read_path Tools)/ExcelToDB

dotnet publish "$toolDir/ExcelToDB/ExcelToDB.csproj" -c Release --nologo "-p:LocalizationDir=$module"
exec dotnet "$toolDir/bin/ExcelToDB.dll"
