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
    dotnet --list-runtimes | grep -Eq '^Microsoft\.NETCore\.App 11\.0\.[0-9]+ '
}
