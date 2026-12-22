#!/bin/sh
set -eu
if [ -t 0 ] && [ -t 1 ]; then
    printf '\033]0;Unity RPC - Server\007'
    trap 'printf "\nService stopped. Press Enter to close. "; IFS= read -r answer || :' 0
    trap 'exit 130' INT
fi
export PATH="${DOTNET_ROOT:-$HOME/.dotnet}:/opt/homebrew/bin:/usr/local/bin:/usr/local/share/dotnet:$PATH"
root=$(CDPATH= cd "$(dirname "$0")" && pwd)
cd "$root"
if ! command -v dotnet >/dev/null 2>&1; then
    echo "RPC Server requires .NET 11. Install the .NET 11 SDK or set DOTNET_ROOT." >&2
    exit 1
fi
if [ -f "$root/bin/server/RpcServer.dll" ]; then
    if ! dotnet --list-runtimes | grep -q '^Microsoft.AspNetCore.App 11\.'; then
        echo "Install the ASP.NET Core 11 runtime or the .NET 11 SDK." >&2
        exit 1
    fi
    dotnet "$root/bin/server/RpcServer.dll" --config "$root/config.json" "$@"
else
    if ! dotnet --list-sdks | grep -Eq '^(1[1-9]|[2-9][0-9])\.'; then
        echo "Building RpcServer from source requires the .NET 11 SDK." >&2
        exit 1
    fi
    dotnet run --no-launch-profile --project "$root/RpcServer/RpcServer.csproj" -c Release -- --config "$root/config.json" "$@"
fi
