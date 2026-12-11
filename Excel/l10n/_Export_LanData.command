#!/bin/sh
set -eu

type=ExcelToLanguage
excelPath=$(CDPATH= cd -P -- "$(dirname "$0")" && pwd)
client=$excelPath/../../Client
assetsPath=$client/Client/Assets/Res/Config/raw/Tabs/Lan
export type excelPath assetsPath

os=$(uname -s)
arch=$(uname -m)
case "$os/$arch" in
    Darwin/arm64) rid=osx-arm64 ;;
    Darwin/x86_64)
        rid=osx-x64
        if [ "$(sysctl -n sysctl.proc_translated 2>/dev/null)" = 1 ]; then rid=osx-arm64; fi
        ;;
    Linux/x86_64) rid=linux-x64 ;;
    Linux/aarch64|Linux/arm64) rid=linux-arm64 ;;
    *) printf 'ExcelToDB does not support %s/%s.\n' "$os" "$arch" >&2; exit 1 ;;
esac

tool=$client/Tools/ExcelToDB/publish/$rid/ExcelToDB
if [ ! -x "$tool" ]; then
    printf 'ExcelToDB is missing or not executable: %s\n' "$tool" >&2
    exit 1
fi
exec "$tool" false
