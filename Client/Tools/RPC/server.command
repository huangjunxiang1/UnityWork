#!/bin/zsh
export PATH="/opt/homebrew/bin:/usr/local/bin:$PATH"
script="${0:A:h}/ps1/Start-RpcServer.ps1"
if [[ ! -t 0 || $# -gt 0 ]]; then
    exec pwsh -NoProfile -File "$script" "$@"
fi
while true; do
    pwsh -NoProfile -File "$script" "$@"
    result=$?
    while true; do
        read -r "answer?[R] Restart server    [Q] Close window: " || exit "$result"
        case "$answer" in
            [Rr]) break ;;
            [Qq]) exit "$result" ;;
        esac
    done
done
