#!/usr/bin/env bash
# Install Playnite for Linux for the current user, like an app: no terminal needed afterwards.
#
#   linux/install.sh              build and install (run it again to update)
#   linux/install.sh --uninstall  remove the program (your library is kept)
#
# In a release download (linux/package.sh), the program is already built (app/) and this
# script installs it as it is: no .NET SDK needed.
#
# What it puts where:
#   ~/.local/opt/playnite/                       the program (self-contained: .NET comes with it)
#   ~/.local/bin/playnite                        command-line launcher (link)
#   ~/.local/share/applications/playnite.desktop start menu entry (pin it to the taskbar from there)
#   ~/.local/share/icons/hicolor/256x256/apps/playnite.png
#
# Your library stays in ~/.local/share/playnite and is never touched. Entries that started the
# development build (start at login, game shortcuts on the desktop, the Sunshine app) are
# pointed at the installed copy; the originals are kept in ~/.local/share/playnite-install-backup.
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
if [ -x "$HERE/app/Playnite.UI" ]; then
    PREBUILT="$HERE/app"
    LOGO="$HERE/playnite.png"
    UPDATE_HINT="Download a newer release and run its install.sh to update; ./install.sh --uninstall to remove."
else
    PREBUILT=""
    cd "$HERE/.."
    LOGO="source/Playnite.UI/Assets/Images/applogo.png"
    UPDATE_HINT="Run linux/install.sh again to update; linux/install.sh --uninstall to remove."
fi

DATA_HOME="${XDG_DATA_HOME:-$HOME/.local/share}"
CONFIG_HOME="${XDG_CONFIG_HOME:-$HOME/.config}"
DEST="$HOME/.local/opt/playnite"
BIN="$DEST/Playnite.UI"
LINK="$HOME/.local/bin/playnite"
ENTRY="$DATA_HOME/applications/playnite.desktop"
ICON="$DATA_HOME/icons/hicolor/256x256/apps/playnite.png"

refresh_menus() {
    # Tests run the installer with a stand-in HOME; they must not rebuild the real session's menu cache.
    [ "${PLAYNITE_INSTALL_NO_REFRESH:-}" = 1 ] && return 0
    command -v update-desktop-database >/dev/null && update-desktop-database -q "$DATA_HOME/applications" 2>/dev/null || true
    command -v gtk-update-icon-cache >/dev/null && gtk-update-icon-cache -q -t "$DATA_HOME/icons/hicolor" 2>/dev/null || true
    for k in kbuildsycoca6 kbuildsycoca5; do
        command -v "$k" >/dev/null && { "$k" >/dev/null 2>&1 || true; break; }
    done
}

if [ "${1:-}" = "--uninstall" ]; then
    rm -rf "$DEST"
    rm -f "$ENTRY" "$ICON"
    [ -L "$LINK" ] && rm -f "$LINK"
    refresh_menus
    echo "Playnite removed. Your library is still in $DATA_HOME/playnite."
    echo "Start-at-login, desktop game shortcuts and the Sunshine app still point at $BIN."
    exit 0
elif [ $# -gt 0 ]; then
    echo "usage: $0 [--uninstall]" >&2
    exit 2
fi

STAGE="$DEST.new"
rm -rf "$STAGE"
if [ -n "$PREBUILT" ]; then
    echo "Installing Playnite..."
    mkdir -p "$(dirname "$DEST")"
    cp -a "$PREBUILT" "$STAGE"
else
# Prefer a system dotnet; fall back to a per-user install in ~/.dotnet (as dev.sh).
if ! command -v dotnet >/dev/null && [ -x "$HOME/.dotnet/dotnet" ]; then
    export DOTNET_ROOT="$HOME/.dotnet"
    export PATH="$DOTNET_ROOT:$PATH"
fi
if ! command -v dotnet >/dev/null; then
    echo "The .NET 10 SDK is needed to build Playnite (only for installing; the installed app doesn't need it)." >&2
    exit 1
fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1

case "$(uname -m)" in
    x86_64) RID=linux-x64 ;;
    aarch64) RID=linux-arm64 ;;
    *) echo "Unsupported processor: $(uname -m)" >&2; exit 1 ;;
esac

# The version from the latest release tag: "0.2.0" on the tag itself, "0.2.0-dev.3" three commits after it,
# so the update check knows how new this build is.
VERSION_ARG=()
if DESCRIBE="$(git describe --tags --long --match 'v[0-9]*' 2>/dev/null)"; then
    TAG="${DESCRIBE%-*-g*}"; AHEAD="${DESCRIBE#"$TAG"-}"; AHEAD="${AHEAD%%-*}"
    VERSION="${TAG#v}"; [ "$AHEAD" = 0 ] || VERSION="$VERSION-dev.$AHEAD"
    VERSION_ARG=(-p:InformationalVersion="$VERSION")
fi
echo "Building Playnite (release, $RID)..."
# Upstream's code has warnings that a release build would otherwise treat as errors.
dotnet publish source/Playnite.UI -c Release -r "$RID" --self-contained \
    -p:TreatWarningsAsErrors=false "${VERSION_ARG[@]}" -o "$STAGE" -v q -nologo | grep -v -e ': warning ' || true
fi
[ -x "$STAGE/Playnite.UI" ] || { echo "Build failed." >&2; exit 1; }

# Swap in the new build. A Playnite that is running keeps working from the old files until it quits.
rm -rf "$DEST.old"
[ -d "$DEST" ] && mv "$DEST" "$DEST.old"
mv "$STAGE" "$DEST"
rm -rf "$DEST.old"

mkdir -p "$(dirname "$LINK")" "$(dirname "$ENTRY")" "$(dirname "$ICON")"
ln -sfn "$BIN" "$LINK"
cp "$LOGO" "$ICON"

# Gamescope's session gets its own entry when gamescope is installed.
GAMESCOPE_ACTION=""
command -v gamescope >/dev/null && GAMESCOPE_ACTION="gamescope;"
cat > "$ENTRY" <<EOF
[Desktop Entry]
Type=Application
Name=Playnite
GenericName=Game Library
Comment=All your games in one library
Exec="$BIN" %U
Icon=playnite
Terminal=false
Categories=Game;
Keywords=games;library;launcher;steam;lutris;
StartupWMClass=Playnite.UI
Actions=fullscreen;desktop;$GAMESCOPE_ACTION

[Desktop Action fullscreen]
Name=Fullscreen Mode
Exec="$BIN" --fullscreen

[Desktop Action desktop]
Name=Desktop Mode
Exec="$BIN" --desktop
EOF
if [ -n "$GAMESCOPE_ACTION" ]; then
    cat >> "$ENTRY" <<EOF

[Desktop Action gamescope]
Name=Fullscreen Mode (Gamescope)
Exec="$BIN" --gamescope-session
EOF
fi
refresh_menus

# Point entries that started the development build at the installed copy:
#   env DOTNET_ROOT=... <repo>/source/Playnite.UI/bin/<config>/<tfm>/Playnite.UI
#   <dotnet> <repo>/source/Playnite.UI/bin/<config>/<tfm>/Playnite.UI.dll
DEV='((env DOTNET_ROOT=[^ "]+ )|([^ "]*dotnet ))?[^ "]*/source/Playnite\.UI/bin/[^ "]+/Playnite\.UI(\.dll)?'
# Each changed file is first copied to one dated backup folder, under its path relative to home
# (copies next to the originals would show up as extra launchers on the desktop).
BACKUP="$DATA_HOME/playnite-install-backup/$(date +%Y%m%d-%H%M%S)"
repoint() {
    local file="$1"
    [ -f "$file" ] && grep -Eq "$DEV" "$file" || return 0
    local rel="${file#"$HOME"/}"
    mkdir -p "$BACKUP/$(dirname "$rel")"
    cp -p "$file" "$BACKUP/$rel"
    sed -E -i "s#$DEV#$BIN#g" "$file"
    echo "  updated $file"
}
echo "Old shortcuts that started the development build (autostart, Sunshine, desktop):"
repoint "$CONFIG_HOME/autostart/playnite.desktop"
repoint "$CONFIG_HOME/sunshine/apps.json"
DESKTOP_DIR="$(xdg-user-dir DESKTOP 2>/dev/null || echo "$HOME/Desktop")"
if [ -d "$DESKTOP_DIR" ]; then
    for f in "$DESKTOP_DIR"/*.desktop; do
        [ -e "$f" ] && repoint "$f"
    done
fi
if [ -d "$BACKUP" ]; then
    echo "  (the files as they were: $BACKUP)"
else
    echo "  none found (that's fine)"
fi

echo
echo "Installed. Find Playnite in the start menu (right-click it to pin it to the taskbar),"
echo "or run 'playnite' (--fullscreen, --desktop)."
echo "$UPDATE_HINT"
