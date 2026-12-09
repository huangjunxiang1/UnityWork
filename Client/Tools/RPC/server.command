#!/bin/sh
set -eu
rpc_port=8888
if [ -t 0 ] && [ -t 1 ]; then
    printf '\033]0;Unity RPC - Server\007'
    trap 'printf "\nService stopped. Press Enter to close. "; IFS= read -r answer || :' 0
    trap 'exit 130' INT
fi
export PATH="/opt/homebrew/bin:/usr/local/bin:/usr/local/share/dotnet:$PATH"
root=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
if [ -f "$root/bin/server/RpcServer.dll" ]; then
    dotnet "$root/bin/server/RpcServer.dll" --config "$root/config.json" --port "$rpc_port" "$@"
else
    dotnet run --no-launch-profile --project "$root/RpcServer/RpcServer.csproj" -c Release -- --config "$root/config.json" --port "$rpc_port" "$@"
fi
