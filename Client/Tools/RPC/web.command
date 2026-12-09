#!/bin/sh
set -eu
rpc_port=8088
if [ -t 0 ] && [ -t 1 ]; then
    printf '\033]0;Unity RPC - Web\007'
    trap 'printf "\nService stopped. Press Enter to close. "; IFS= read -r answer || :' 0
    trap 'exit 130' INT
fi
export PATH="/opt/homebrew/bin:/usr/local/bin:/usr/local/share/dotnet:$PATH"
root=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
if [ -f "$root/bin/web/RpcWeb.dll" ]; then
    dotnet "$root/bin/web/RpcWeb.dll" --config "$root/config.json" --port "$rpc_port" "$@"
else
    dotnet run --no-launch-profile --project "$root/WebServer/RpcWeb.csproj" -c Release -- --config "$root/config.json" --port "$rpc_port" "$@"
fi
