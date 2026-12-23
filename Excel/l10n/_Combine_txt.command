#!/bin/sh
set -eu
type=CombineLanguage
excelPath=$(CDPATH= cd -P -- "$(dirname "$0")" && pwd)
repo=$excelPath
while [ ! -f "$repo/Repository.config" ]; do
    [ "$repo" != / ] || { echo "Repository.config not found" >&2; exit 1; }
    repo=$(dirname "$repo")
done
read_path() {
    value=$(sed -n "s/^$1=//p" "$repo/Repository.config" | tr -d '\r')
    [ -n "$value" ] || { echo "Missing $1 in $repo/Repository.config" >&2; exit 1; }
    printf '%s/%s\n' "$repo" "$value"
}
export type excelPath
toolDir=$(read_path Tools)/ExcelToDB
. "$toolDir/EnsureEnvironment.sh"
ensure_dotnet

dotnet publish "$toolDir/ExcelToDB/ExcelToDB.csproj" -c Release --nologo
exec dotnet "$toolDir/bin/ExcelToDB.dll"
