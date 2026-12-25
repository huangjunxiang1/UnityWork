#!/bin/sh
set -eu
if [ -t 0 ] && [ "${1:-}" != "--no-pause" ]; then
    trap 'printf "\nPress Enter to close. "; IFS= read -r answer || :' EXIT
fi
cd "$(dirname "$0")"
[ "$(uname -s)" = Darwin ] || { echo "Run Publish.command on macOS." >&2; exit 1; }
if [ "$(sysctl -n hw.optional.arm64 2>/dev/null || echo 0)" = 1 ]; then
    arch=arm64
else
    arch=x64
fi
has_sdk() {
    command -v dotnet >/dev/null 2>&1 &&
        dotnet --list-sdks | grep -Eq '^11\.0\.[0-9]+ '
}
export PATH="${DOTNET_ROOT:-$HOME/.dotnet}:$HOME/.dotnet:/opt/homebrew/bin:/usr/local/bin:/usr/local/share/dotnet:$PATH"
if ! has_sdk; then
    echo "Installing .NET 11 SDK for the current user..."
    installer=$(mktemp -t updater-dotnet)
    if ! curl -fSL --proto '=https' --proto-redir '=https' https://dot.net/v1/dotnet-install.sh -o "$installer" ||
       ! bash "$installer" --channel 11.0 --architecture "$arch" --install-dir "$HOME/.dotnet" --no-path; then
        rm -f "$installer"
        exit 1
    fi
    rm -f "$installer"
    export DOTNET_ROOT="$HOME/.dotnet"
    export PATH="$DOTNET_ROOT:$PATH"
    hash -r
    has_sdk || { echo "Cannot find .NET 11 SDK." >&2; exit 1; }
fi
[ -s Keys/public.xml ] || { echo "Missing trusted release key Keys/public.xml" >&2; exit 1; }
publish_profile() {
    rid=$1
    case "$rid" in
        osx-*) ;;
        *) dotnet publish Project/Updater.csproj -c Release "-p:PublishProfile=$rid" -o "$PWD/bin/$UpdaterProfileName/$rid" --nologo; return ;;
    esac
    out="$PWD/bin/$UpdaterProfileName/$rid"
    stage="$PWD/Project/obj/publish/$UpdaterProfileName/$rid"
    dotnet publish Project/Updater.csproj -c Release "-p:PublishProfile=$rid" -o "$stage" --nologo
    app="$out/Updater.app"
    mkdir -p "$app/Contents/MacOS"
    install -m 755 "$stage/Updater" "$app/Contents/MacOS/Updater"
cat > "$app/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0">
<dict>
  <key>CFBundleExecutable</key><string>Updater</string>
  <key>CFBundleIdentifier</key><string>com.unitywork.updater</string>
  <key>CFBundleName</key><string>Updater</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleVersion</key><string>1</string>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST
    plutil -lint "$app/Contents/Info.plist"
    codesign --force --sign - "$app"
    codesign --verify --strict "$app"
    echo "[OK] $app"
}

# Read the game modes, URL definitions and overrides from Publish.bat.
root=$PWD
while [ ! -f "$root/Repository.config" ] && [ "$root" != / ]; do
    root=$(dirname "$root")
done
config="$root/Repository.config"
[ -f "$config" ] || config=/dev/null
targets=$(awk -F '[[:space:]=]+' '
    $1=="LanIP" {host=$2}
    $1=="DownloadPort" {port=$2}
    /^set "GameMode\./ {
        sub(/^set "GameMode\./, "")
        sub(/"[[:space:]]*$/, "")
        i=index($0,"=")
        modes[substr($0,1,i-1)]=substr($0,i+1)
    }
    /^set "(UpdaterUrl|OverrideUrl)\./ {
        override = /^set "OverrideUrl\./
        sub(/^set "(UpdaterUrl|OverrideUrl)\./, "")
        sub(/"[[:space:]]*$/, "")
        i=index($0,"=")
        name=substr($0,1,i-1)
        url=substr($0,i+1)
        sub(/%GameMode\.[^%]+%/, modes[name], url)
        if (host && port) sub(/%RepoUrl%/, "http://" host ":" port, url)
        if (!override || length(url)) urls[name]=url
    }
    END {for (name in urls) {if (!modes[name]) exit 1; print name, modes[name], urls[name]}}
' "$config" Publish.bat)
[ -n "$targets" ] || { echo "No targets in Publish.bat." >&2; exit 1; }
while IFS=' ' read -r UpdaterProfileName BuildFlavor BootstrapUrl; do
    case "$BootstrapUrl" in
        http://*|https://*) ;;
        *) echo "Check Repository.config or UpdaterUrl.$UpdaterProfileName" >&2; exit 1 ;;
    esac
    export BootstrapUrl BuildFlavor
    for profile in Project/Properties/PublishProfiles/*.pubxml; do
        [ -f "$profile" ] || { echo "No publish profiles." >&2; exit 1; }
        name=${profile##*/}
        publish_profile "${name%.pubxml}"
    done
done <<EOF
$targets
EOF
