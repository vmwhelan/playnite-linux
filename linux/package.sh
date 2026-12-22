#!/usr/bin/env bash
# Build a release download: a self-contained Playnite (no .NET needed) with an installer.
#
#   linux/package.sh 0.1.0        -> artifacts/playnite-linux-0.1.0-x64.tar.gz (and .sha256)
#   linux/package.sh 0.1.0 arm64  -> ...-arm64.tar.gz
#
# Unpack it and run ./install.sh (the same installer as linux/install.sh, using the prebuilt app).
set -euo pipefail
cd "$(dirname "$0")/.."
VERSION="${1:?usage: $0 VERSION [x64|arm64]}"
ARCH="${2:-x64}"
[[ "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+([.-][0-9A-Za-z.-]+)?$ ]] || { echo "Version should look like 0.1.0" >&2; exit 2; }

if ! command -v dotnet >/dev/null && [ -x "$HOME/.dotnet/dotnet" ]; then
    export DOTNET_ROOT="$HOME/.dotnet"
    export PATH="$DOTNET_ROOT:$PATH"
fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1

NAME="playnite-linux-$VERSION"
OUT="artifacts"
WORK="$OUT/$NAME"
rm -rf "$WORK"
mkdir -p "$WORK"

echo "Building Playnite $VERSION (linux-$ARCH)..."
# The release version shows in About and the log; the assembly versions stay as they are,
# since add-ons see them as Playnite's API version.
dotnet publish source/Playnite.UI -c Release -r "linux-$ARCH" --self-contained \
    -p:TreatWarningsAsErrors=false -p:InformationalVersion="$VERSION" \
    -o "$WORK/app" -v q -nologo | grep -v -e ': warning ' || true
[ -x "$WORK/app/Playnite.UI" ] || { echo "Build failed." >&2; exit 1; }
# Debug symbols make the download much bigger; leave them out.
find "$WORK/app" -name '*.pdb' -delete

cp linux/install.sh "$WORK/install.sh"
cp source/Playnite.UI/Assets/Images/applogo.png "$WORK/playnite.png"
cp linux/README.md "$WORK/README.md"
cp LICENSE.md "$WORK/LICENSE.md"

TAR="$NAME-$ARCH.tar.gz"
tar -C "$OUT" -czf "$OUT/$TAR" "$NAME"
(cd "$OUT" && sha256sum "$TAR" > "$TAR.sha256")
rm -rf "$WORK"
echo "Made $OUT/$TAR ($(du -h "$OUT/$TAR" | cut -f1))"
