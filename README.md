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
  and the itch.io app. Games start and install through their own launcher.
- **Emulation**: finds installed emulators (packages, Flatpaks, AppImages),
  RetroArch cores, scans ROM folders with upstream's scanner, and reads ES-DE's
  systems, emulator choices, gamelists, collections and downloaded artwork.
- **Windows games** added by hand run through umu-launcher/Proton or Wine.
- **Fullscreen mode** for the couch and Steam Deck-style setups, driven by a
  controller (SDL2), and usable from Sunshine/Moonlight.
- **Upstream's desktop features**: grid, details and list views, filters and
  presets, grouping, search (Ctrl+F), game editing, metadata from IGDB, the
  Steam Store and ES-DE, statistics, backup and restore, tray icon,
  notifications.
- **Compatible with Windows Playnite**: a library folder copied from Windows
  opens unchanged, and imported games are matched rather than duplicated.

| Grid view | Fullscreen mode |
|---|---|
| ![Grid view](linux/screenshots/desktop-grid.png) | ![Fullscreen mode](linux/screenshots/fullscreen.png) |

(Screenshots use generated demo games.)

## Status

Early. No packaged release yet: build it from source. The full
feature list, keyboard and controller controls, and porting notes are in
[linux/README.md](linux/README.md).

## Build and run

Needs the .NET 10 SDK, SDL2 for controllers, and umu-launcher or Wine for
Windows games.

```sh
git clone https://github.com/vmwhelan/playnite-linux.git
cd playnite-linux
linux/dev.sh run                  # desktop mode
linux/dev.sh run --fullscreen     # fullscreen mode
linux/dev.sh test                 # tests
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
