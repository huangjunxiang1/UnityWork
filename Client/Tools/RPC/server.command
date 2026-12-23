#!/bin/sh
set -eu
if [ -t 0 ] && [ -t 1 ]; then
    printf '\033]0;Unity RPC - Server\007'
    trap 'printf "\nService stopped. Press Enter to close. "; IFS= read -r answer || :' 0
    trap 'exit 130' INT
fi
ensure_dotnet() {
    export PATH="${DOTNET_ROOT:-$HOME/.dotnet}:/opt/homebrew/bin:/usr/local/bin:/usr/local/share/dotnet:$PATH"
    if has_dotnet; then return 0; fi
    if [ "$(uname -s)" != Darwin ]; then
        echo "Install the .NET 11 SDK." >&2
        return 1
    fi
    echo "Installing .NET SDK 11 for the current user..."
    installer=$(mktemp -t unitywork-dotnet)
    if ! curl -fsSL --proto '=https' --proto-redir '=https' https://dot.net/v1/dotnet-install.sh -o "$installer" ||
       ! bash "$installer" --channel 11.0 --install-dir "$HOME/.dotnet" --no-path; then
        rm -f "$installer"
        echo "Installation failed. See https://dotnet.microsoft.com/download/dotnet/11.0" >&2
        return 1
    fi
    rm -f "$installer"
    export DOTNET_ROOT="$HOME/.dotnet"
    export PATH="$DOTNET_ROOT:$PATH"
    hash -r
    has_dotnet || { echo "Unable to verify .NET installation." >&2; return 1; }
}
has_dotnet() {
    command -v dotnet >/dev/null 2>&1 || return 1
    dotnet --list-sdks | grep -Eq '^11\.0\.[0-9]+ ' || return 1
    dotnet --list-runtimes | grep -Eq '^Microsoft\.AspNetCore\.App 11\.0\.[0-9]+ '
}

root=$(CDPATH= cd "$(dirname "$0")" && pwd)
cd "$root"
project="$root/RpcServer/RpcServer.csproj"
entry="$root/bin/server/RpcServer.dll"
if [ -f "$project" ]; then
    ensure_dotnet
    dotnet publish "$project" -c Release --nologo -o "$root/bin/server"
elif [ ! -f "$entry" ]; then
    echo "Missing both $project and $entry." >&2
    exit 1
fi
dotnet "$entry" --config "$root/config.json" "$@"
