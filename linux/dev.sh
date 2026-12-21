#!/usr/bin/env bash
# Build, test and run the Linux port.
#   linux/dev.sh build        build everything
#   linux/dev.sh test         core tests + headless UI smoke test (snapshots in ./linux/snapshots)
#   linux/dev.sh run [args]   run the app (args: --fullscreen, --desktop, --user-data-dir DIR)
set -euo pipefail
cd "$(dirname "$0")/.."

# Prefer a system dotnet; fall back to a per-user install in ~/.dotnet.
if ! command -v dotnet >/dev/null && [ -x "$HOME/.dotnet/dotnet" ]; then
    export DOTNET_ROOT="$HOME/.dotnet"
    export PATH="$DOTNET_ROOT:$PATH"
fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1

case "${1:-build}" in
    build)
        dotnet build source/Playnite.Linux.slnx
        ;;
    test)
        dotnet test source/Tests/Playnite.Core.Tests
        dotnet run --project source/Tests/Playnite.UI.Snapshots -- "$PWD/linux/snapshots"
        ;;
    run)
        shift
        dotnet build source/Playnite.UI -v q
        exec source/Playnite.UI/bin/Debug/net10.0/Playnite.UI "$@"
        ;;
    *)
        echo "usage: $0 {build|test|run [args]}" >&2
        exit 2
        ;;
esac
