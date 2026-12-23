# Playnite for Linux

[Playnite](https://github.com/JosefNemec/Playnite), the open source video game
library manager, ported to Linux. The C# core runs on .NET 10 and the interface
is rebuilt in [Avalonia](https://avaloniaui.net), keeping upstream's layout,
desktop mode and controller-friendly fullscreen mode.

![Desktop mode](linux/screenshots/desktop.png)

## What it does

- **One library for every launcher**: Steam (installed and, with an API key,
  owned games), Lutris (and the stores connected to it: GOG, Epic, EA,
  Ubisoft, Battle.net, Amazon, itch.io, Humble), Heroic (Epic, GOG, Amazon)
  the itch.io app and Bottles. Games start and install through their own
  launcher.
- **Emulation**: finds installed emulators (packages, Flatpaks, AppImages),
  RetroArch cores, scans ROM folders with upstream's scanner, and reads ES-DE's
  systems, emulator choices, gamelists, collections and downloaded artwork.
- **Windows games** added by hand run through umu-launcher/Proton or Wine.
- **Fullscreen mode** for the couch and Steam Deck-style setups, driven by a
  controller (SDL2), usable from Sunshine/Moonlight, and as a gamescope
  session from the login screen, like Steam Deck's Game Mode. Games can also
  run in gamescope with upscaling, frame limits and HDR.
- **Upstream's desktop features**: grid, details and list views, filters and
  presets, grouping with pinned groups, multi-select and bulk editing, Library
  Manager, search (Ctrl+F), game editing, metadata from IGDB, the Steam Store,
  ES-DE and SteamGridDB, statistics, backup and restore, tray icon,
  notifications, themes.
- **Add-ons** built with Playnite's SDK for .NET 10: library, metadata and
  generic plugins with menus, events, sidebar and top panel items, search
  commands, controller events and web views, plus an add-on browser. Add-ons
  made for Windows Playnite run only if they don't use WPF or Windows Forms
  (the browser checks before installing).
- **Compatible with Windows Playnite**: a library folder copied from Windows
  opens unchanged, and imported games are matched rather than duplicated.

| Grid view | Fullscreen mode |
|---|---|
| ![Grid view](linux/screenshots/desktop-grid.png) | ![Fullscreen mode](linux/screenshots/fullscreen.png) |

(Screenshots use generated demo games.)

## Install

Download the latest `playnite-linux-<version>-x64.tar.gz` from
[Releases](https://github.com/vmwhelan/playnite-linux/releases/latest), then:

```sh
tar xzf playnite-linux-*-x64.tar.gz
cd playnite-linux-*/
./install.sh                  # ./install.sh --uninstall removes it
```

.NET comes with it, so you don't need to install it. Playnite appears in the
start menu, with Fullscreen Mode and Desktop Mode in its right-click menu. You
also need SDL2 for controllers, umu-launcher or Wine for Windows games, and
WebKitGTK 4.1 for add-ons that use web views.

## Status

Early, but it's in daily use. The full feature list, keyboard and controller
controls, and porting notes are in [linux/README.md](linux/README.md).

## Build from source

Needs the .NET 10 SDK, plus the libraries above.

```sh
git clone https://github.com/vmwhelan/playnite-linux.git
cd playnite-linux
linux/dev.sh run                  # desktop mode
linux/dev.sh run --fullscreen     # fullscreen mode
linux/dev.sh test                 # tests
linux/install.sh                  # build and install like a release
```

Your library lives in `~/.local/share/playnite`.

## About this fork

This is an independent fork of Playnite 10. Upstream's next version is a
Windows-only rewrite, so changes don't flow between the two. The Linux app is
in `source/Playnite.UI` (Avalonia) and `source/Playnite.Core`; it reuses
upstream's game database, SDK, emulator definitions and much of its core code
from the rest of `source/`.

Playnite is by [Josef Nemec](https://github.com/JosefNemec) and contributors.
Like upstream, this fork is released under the [MIT license](LICENSE.md).
