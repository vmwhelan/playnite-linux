# Playnite for Linux

A port of [Playnite](https://github.com/JosefNemec/Playnite) 10 to Linux: the C#
core moved to .NET 10 and the UI rebuilt in [Avalonia](https://avaloniaui.net).
This is an independent fork. Upstream's next version (Playnite 11) is a private,
Windows-only rewrite, so changes here won't flow back and forth automatically.

License: MIT, same as upstream.

## Status

Early. What works today:

- **Library**: the upstream game database (LiteDB 4), so a library folder copied
  from Windows Playnite opens unchanged. Settings, emulator definitions and
  localization files are shared with upstream.
- **First-time setup**, on a fresh install (settings brought over from Windows
  Playnite skip it): choose the libraries to import (those found are
  checked; optional Steam Web API key), set up IGDB with step-by-step Twitch
  developer instructions and a Test button, and whether new games get
  metadata. Nothing is imported until Finish, so the first import already
  uses IGDB. Run it again from the Playnite menu (*First-Time Setup…*).
- **Library import**, run on startup and with *Update library* (F5). Games
  uninstalled in their launcher are flagged as not installed.
  - **Steam**: every library folder, plus non-Steam games added to Steam, with
    Steam's own artwork, play time and last played. With an optional Steam Web
    API key (Settings), owned games that aren't installed are added too.
  - **Lutris**: installed games, plus games you own on the stores connected in
    Lutris: GOG, Epic, EA app, Ubisoft Connect, Battle.net, Amazon, itch.io
    and Humble. Their Source is the store. Owned games install through Lutris.
  - **Heroic**: Epic, GOG and Amazon games (owned and installed), and games
    added to Heroic by hand. They start through `heroic://launch`, and are
    installed in Heroic itself.
  - **itch.io app**: installed and owned games, started with
    `itch://caves/…/launch`.
  - **Bottles** (native or Flatpak): the programs added to each bottle,
    including bottles kept outside Bottles' folder, with the cover picked in
    Bottles' Library view. They start with `bottles-cli run`, so the bottle's
    runner, DXVK and settings apply. Programs hidden in Bottles are left out;
    every other program comes in (hide tools and installers in Playnite).

  Steam, Epic, GOG, Amazon and itch.io use upstream Playnite's library and game
  ids, so games in a library brought over from Windows are matched, not
  duplicated. EA, Ubisoft and Battle.net have no Linux client; they come in
  through Lutris.
- **Installing**: *Install* and *Uninstall* on Steam games hand the job to Steam
  (`steam://install`, `steam://uninstall`). Playnite watches Steam's app
  manifests and updates the game when Steam finishes.
- **Settings** (F4): upstream's window, with a page tree and Save/Cancel.
  Changes preview right away and Cancel undoes them. The pages are:
  - General: start mode, start at login (an XDG autostart entry), start
    minimized, what happens when a game starts and closes;
  - Appearance: background blur and darkening; which fields the details pane
    shows; Grid View cover size, shape, spacing, names and darkening;
  - Appearance › General: the desktop font (Inter by default; Windows
    Playnite's Trebuchet MS once Microsoft's core fonts are installed, e.g.
    `ttf-ms-fonts` from the AUR, or any installed font);
  - Fullscreen, Libraries (which to import, update frequency, Steam API key),
    Metadata (which fields to download), Sorting (automatic sorting names), and
    Windows Games (runner and Proton version);
  - Auto Close Clients (close Steam with `steam://exit` after a game), Import
    Exclusion List, Input (guide button, swap A/B) and Advanced (folders).

  Fullscreen mode has its own controller-friendly settings list.
- **Desktop mode**: laid out like upstream's default theme (same colors, blurred
  game background, no system title bar: minimize, maximize and close sit in the
  top panel, which also moves the window; Settings › General can bring the
  system title bar back): Details, Grid and List views (the list has upstream's
  columns: right-click the header bar to pick them, drag edges to resize, drag headers
  to reorder, click to sort; they're kept in `config.json` as upstream does),
  a game menu like upstream's (right-click: links, open the install folder,
  desktop shortcut, install size, favorite/hide, categories, completion
  status), the full game editor (General, Advanced, Media, Links,
  Installation, Actions and Scripts tabs; game scripts run with bash),
  a statistics page (overview, most played, completion status, libraries, also
  for one genre/platform/...), a filter panel (installed,
  favorites, hidden, library, platform, genre, developer, publisher, category,
  features, tags, completion; Library is the library that imported a game,
  with games added in Playnite under *Emulated* or *Added manually*, and
  Source is its store; counts leave out hidden games unless *Hidden* is on),
  search and sort, middle-button autoscroll in the lists (hold the middle
  button and move the pointer up or down: the list scrolls that way, faster
  further out, until you let go), grouping (by library, source,
  platform, genre, year, last played, time played, score, install drive and
  more, with collapsible groups; right-click a group header to pin it to the
  top of that grouping, e.g. PC (Windows) and PC (Linux) first), an explorer panel to browse by one field, and
  the game overview laid out like upstream's (background banner with the cover,
  one value per line; clicking a library, platform, genre, company, feature,
  category or tag shows only games with it, the install folder opens in the
  file manager) with all
  of a game's details, links and description. The game menu (right-click or
  *More*) plays or installs, marks favorites, hides, edits, downloads metadata,
  uninstalls and removes. *Add Game* works as upstream's: *Manually…* opens
  the editor on a new game; *Scan Automatically…* is upstream's "Select Games
  to Import" (browse for a program, scan a folder for programs, AppImages,
  scripts and `.exe` files, or *Detect Installed* applications from your
  desktop's menu, Flatpak apps included); *Flatpak Application…* takes the
  place of upstream's Microsoft Store item. *Emulated Game…* scans folders of
  ROMs and disc images (see Emulation).
  - **Several games at once**: Ctrl/Shift-click (or Ctrl+A) selects several
    games, and the game menu then acts on all of them (favorites, hide, desktop
    shortcuts, install size, Set Category, completion status, metadata,
    remove); Delete removes them, F3 opens the bulk editor. The bulk editor has
    the General fields plus Hidden, Favorite and Notes: only fields you change
    are saved, and a list value only some of the games have is partly checked
    and left alone unless you check or clear it.
  - **Filter presets**, as upstream's, at the top of the filter panel: save the
    current filters (and, optionally, sort and grouping), pick, rename and
    delete them. They're kept in the library database, so presets from Windows
    Playnite show up, and the active one is remembered. Presets marked for
    fullscreen join fullscreen mode's preset list. Filters the panel doesn't
    have yet (release year, series, scores...) are ignored when applying one.
  - The game background fades between games as upstream's does (0.5 s), once
    the selection rests (fullscreen 300 ms, desktop 150 ms), so scrolling
    doesn't flash every background.
  - **Library Manager** (*Library › Library Manager…*): genres, companies,
    tags, features, platforms, series, age ratings, regions, sources,
    categories and completion statuses, with their game counts. Add, rename,
    remove, remove unused (platforms an emulator profile uses count as used),
    and, beyond upstream, *Merge* (or rename to a name that's taken): the games
    get the kept value. Changes are saved right away rather than on Save, and
    removing a value also takes it off its games. Platform icons and covers
    aren't editable here yet.
- **Emulation**, as upstream's, with Linux emulators:
  - *Library › Configure Emulators…* holds the emulators, their profiles
    (program, arguments, platforms, file types) and the auto-scan
    configurations. *Import* (upstream's Emulation Import Wizard) finds
    installed emulators: programs on PATH (distribution packages, AppImage
    links), Flatpaks, and AppImages in `~/Applications`, `~/AppImages`,
    `~/.local/bin` or a folder you scan. Each gets upstream's profiles for
    its definition, with Linux arguments; RetroArch gets one profile per
    installed core (from `libretro_directory`, `~/.config/retroarch/cores`
    and the distribution's `libretro` folders), started fullscreen with `-f`
    (upstream leaves that to RetroArch's own setting, which is usually on in
    Windows setups and off in Linux ones).
  - *Download…* in Configure Emulators (upstream's Download Emulators) lists
    the emulators for each platform: which are installed (and how), which
    have a Linux build Playnite runs, and which are on Flathub. *Install*
    opens your software centre (KDE Discover, GNOME Software) at the
    emulator's Flatpak, or its Flathub page when no software centre handles
    `appstream://` links; *Website* opens the emulator's own site. Playnite
    doesn't download or install anything itself. *Import installed
    emulators…* then goes straight to the Import wizard.
  - *Add Game › Emulated Game…* (Ctrl+Q) scans folders with upstream's scanner:
    multi-disc sets and `.cue`/`.bin` pairs become one game, names and regions
    come from the file names (`Game (USA).chd`). Choose the games and import.
    Right-click results (several can be selected) to exclude their files, or
    the folders they're in, from scans, as upstream: they leave the list and
    go into the scanner's exclusions, in the saved scanner too, so later scans
    and *Update Game Library* skip them. Configure Emulators › Auto-scan
    configurations lists and removes exclusions.
  - **ES-DE**: if ES-DE is set up, *ES-DE Systems* adds a scan for each system
    folder with games in its ROM folder. Each uses the emulator chosen for
    that system in ES-DE if it's set up here; otherwise a standalone emulator,
    otherwise RetroArch with ES-DE's default core. Covers and fan art ES-DE
    downloaded come along. ES-DE's files are only read.
    - Systems added in ES-DE's `custom_systems/es_systems.xml` are found too,
      as the platform their `<platform>` names.
    - ES-DE's emulator names are matched to the profiles here, RetroArch
      cores included ("LRPS2" is the PCSX2 core, "Snes9x - Current" is Snes9x).
    - **Game data** (Settings › Libraries › *Bring in ES-DE's game data*, on
      by default): on library updates, and from *Library › Sync with ES-DE*,
      games whose ROMs are in ES-DE's ROM folder take from its gamelists:
      - play time, play count and last played (the larger value wins, so time
        played in either program counts once);
      - favorite, hidden and completed (added, never cleared);
      - scraped name, description, release date, rating, developer, publisher
        and genres (only into empty fields; the name only for new games);
      - the emulator picked for just that game in ES-DE (new games);
      - ES-DE custom collections, as categories.
  - Scan configurations included in bulk scans are checked for new ROMs by
    *Update Game Library › Update All* (F5) and *› Emulated Folders*.
  - In the game editor, emulator actions pick the emulator and profile, and
    can add to or override its arguments.
- **Metadata**: *Download metadata* fills empty fields (description, genres,
  developers, publishers, features, tags, series, platforms, regions, release
  date, scores, age rating, links, cover and background; install size is
  measured from the install folder) from three sources, in an order you set
  in Settings › Metadata. Each field comes from the first source that has it.
  *Library › Download Metadata…* opens upstream's window:
  - games: all, the ones shown with the current filters, or the selected ones;
  - only fill empty fields, or replace existing values (images too; links are
    only ever added);
  - per field: download it or not (the same switches as Settings › Metadata),
    and which source to ask first (the rest follow in the usual order).
  The choices are remembered. The game menu's *Download Metadata* and the
  download after library updates still only fill empty fields.
  In the game editor's Media tab, the search button on the icon, cover and
  background searches the web for images, as upstream: the search term
  (Settings › Metadata › Web image search; upstream's `"{Name}" cover` by
  default, with {Name}, {ReleaseYear}, {Platform}, {Developers} and
  {Publishers}) goes to Bing Images, the results show as thumbnails with
  their sizes, and the one you pick is downloaded. Icon searches ask for
  transparent images. Upstream reads Google or DuckDuckGo in a hidden
  browser; DuckDuckGo blocks direct requests, so this uses Bing's results
  page. Only the search words are sent, when you search.
  In the game editor, *Download Metadata…* works like upstream's: pick a
  source, search it in *Select Item* (the current match is listed first), and
  for fields that already hold something different choose the current or the
  new value. The sources:
  - **Steam Store** (no account): Steam games by app id, others by exact name.
  - **IGDB** (upstream's default source): needs a free Twitch developer
    client id and secret. Steam games are matched through IGDB's Steam ids,
    others by exact or alternative name.
  - **SteamGridDB** (free API key, Settings › Metadata): community-made
    covers, backgrounds and icons, the only source with icons. Steam games are
    matched by app id, others by exact name and year; adult, humor and
    flashing-image artwork is left out.
  - **LaunchBox Games Database** (no account): the whole database is downloaded
    once (Settings › Metadata) and searched locally; only artwork is fetched per
    game. Matches by name and platform, so it suits emulated games.
- **Fullscreen mode**: controller-first UI (SDL2) with a keyboard fallback, laid
  out like upstream's default fullscreen theme. It has:
  - a grid of poster tiles, shaped like the covers (Settings › Appearance), with
    the number of rows from settings and as many columns as fit, and upstream's
    filter presets (All, Favorites, Most Played, Recently Played) as tabs;
  - upstream's game details screen (the game's background, cover, Time Played,
    Last Played, Release Date and Platform, Play and Game Options buttons and
    the description; LB/RB for the previous/next game) and its game options
    popup (play or install, favorite, hide, download metadata, remove,
    uninstall);
  - upstream's filter sidebar: Clear, Installed, Not installed, Favorite,
    Hidden, Match all filters, Library ›, Platform ›, Category ›, Additional
    filters ›, Sort By, sort order and Filter presets. Right moves over to the
    games with the sidebar still open; left from the first column comes back;
  - search with an on-screen keyboard;
  - a main menu with settings, library update, random game, switch to desktop,
    exit, suspend, restart and power off.

  Controls, as upstream: **A** details, **X** play or install, **Start/Menu** game
  options, **Y** search, **View/Back** main menu, **right stick click** filters,
  **left stick click** filter presets, **LB/RB** previous/next preset, **B** back.
  Also **Guide** opens the main menu and **LT/RT** page through the grid. With
  *Swap A and B* (Settings › Input) A and B trade places. Keyboard: Enter, Esc,
  arrows, X, Y, F (filters), R (presets), F1 (menu), F2/F3 or Q/E (presets),
  Tab or M (game options), Page Up/Down, F11 (back to desktop mode).
- **Launching**: native programs, URLs and URIs (`xdg-open`), shell scripts,
  emulators, and Windows `.exe`/`.bat`/`.msi` through
  [umu-launcher](https://github.com/Open-Wine-Components/umu-launcher) (Proton) or
  Wine, one prefix per game.
- **Tracking**: play time and last played, including games running under
  Wine/Proton (the `.exe` is identified from `/proc`, not the Wine loader).

Not yet: more metadata sources (PCGamingWiki, HowLongToBeat).

## Search window

Ctrl+F (or the magnifier in the top bar) opens upstream's search window:

- with nothing typed, the games played most recently;
- games by name, forgiving typos and matching initials (`gtav` finds Grand
  Theft Auto V), closest names first; uninstalled and hidden games can be
  left out;
- menu commands too, after the games; start with `#` to search only commands.

Enter goes to the game (clearing filters that hide it) or runs the command,
Shift+Enter plays or installs, Ctrl+Enter edits, Esc closes. The box in the top
bar still filters the library by name.

## Menus: tools, clients, help

As upstream's main menu:

- **Tools** runs your software tools: programs, scripts or links kept in the
  library (*Library › Software Tools…* edits them: name, program, arguments,
  working folder). Windows programs (`.exe`) run with umu or Wine. Tools
  brought over from Windows Playnite keep working if their program exists here;
  PowerShell script tools don't run. The tray menu lists them too.
- **Open Client** opens Steam, Lutris, Heroic, the itch.io app or Bottles,
  those found on this computer.
- **Help** opens this guide, upstream's user manual and the project page;
  **About Playnite for Linux** shows the build and upstream's contributors.

## Notifications

The bell in the top panel counts problems Playnite ran into, as upstream:
a library or emulated-folder update that failed for some library, an ES-DE
sync error, a game that wouldn't start or couldn't be handed to its
launcher, and metadata downloads that failed. Each stays listed until you
dismiss it (×, or Dismiss all); a newer error from the same library replaces
the older one, and a clean update clears it. Clicking a game's notification
selects that game. Each notification is also written to the log.

In fullscreen mode the bell and count sit next to the clock, and the main menu
starts with *Notifications (N)* while there are any. In that panel A runs a
notification (a game's selects the game), X dismisses it, Y dismisses all and
B goes back.

## Tray icon

Playnite puts an icon in the system tray (Settings › General › *Show the tray
icon*). Click it to bring the window back. Its menu plays recently played and
favorite installed games, and has Open Playnite, Open Fullscreen Mode and Exit.
As upstream, closing the desktop window keeps Playnite running in the tray
(turn that off to make closing exit), and *Minimize to the tray* hides a
minimized window from the taskbar. Both apply only when the icon is showing.
The icon is a StatusNotifierItem: KDE, Xfce, Cinnamon and most panels show
it; GNOME needs the AppIndicator extension. Without a tray host Playnite
behaves as if the icon were off.

## Backup and restore

Upstream's backups, in the same zip layout (`config.json`, `library/`,
`libraryfiles/` for media):

- **Back Up Data…** (main menu › Backup): pick a file (default
  `~/Documents/Playnite Backups`), and whether to include game media.
- **Restore Data Backup…**: pick a backup and the parts to bring back
  (settings, library, media). What's there now is saved first to
  `~/.local/share/playnite/Backup/before-restore-<date>.zip`, so a restore
  can be undone by restoring that file.
- **Scheduled backups** (Settings › Backup): once a day or once a week, when
  Playnite starts, into a folder you choose, keeping as many older ones as
  you say.

The library can't be copied while it's open, so for either action Playnite
starts a new copy of itself and exits. The new copy waits for the old one to
close, does the job in a small progress window, then opens as usual. Close
running games first.

## Game streaming (Moonlight / Sunshine)

To open Playnite in fullscreen mode when you connect with Moonlight, add an
application in Sunshine whose command is Playnite with `--fullscreen`
(*Settings › Advanced* shows the exact command, with a Copy button). If
Playnite is already running, that start switches the running copy to
fullscreen instead of opening a second one; `--desktop` switches back, for
example as the "undo" of a Sunshine command preparation step.

## Gamescope

[Gamescope](https://github.com/ValveSoftware/gamescope) is Valve's compositor
for games (Steam Deck's Game Mode runs in it). Settings › Gamescope has both
uses:

- **Gamescope session**: fullscreen mode inside gamescope, like a game
  console. Start it on top of the desktop with Start Gamescope Session in the main menu or the search window, the start menu's
  *Fullscreen Mode (Gamescope)*, or `playnite --gamescope-session` (the desktop keeps running underneath). For a
  PC that should start like a console, Settings › Gamescope › Add to Login
  Screen puts **Playnite (Gamescope)** in the login screen's list of sessions
  (it asks for your password and writes
  `/usr/local/share/wayland-sessions/playnite-gamescope.desktop`); a PC that
  logs in by itself shows that list only after logging out. A Playnite
  already running on the desktop closes and the session's takes over.
  Gamescope runs in Steam mode (`-e`): Playnite tags each window as its own or
  a game's and decides which is in front. Games come to the front while they
  start and run, Playnite comes back when they quit, and the **Guide button**
  switches between a running game and Playnite. Exit ends the session; Switch
  to Desktop Mode in a session started from the desktop brings back the desktop
  window. Resolution, frame limit, HDR, variable refresh rate, the MangoHud
  overlay and other gamescope options are in the settings.
- **Games in gamescope**: games Playnite starts itself (Windows games,
  emulators, programs) can open in their own gamescope, for all games or per
  game (Edit Game › Advanced › Run in Gamescope), with window size, game
  resolution, upscaling (FSR, NIS, pixel art), scaling, frame limit, HDR (also
  turned on by a game's Enable HDR Support), variable refresh rate and the
  MangoHud overlay. Steam, Lutris and Heroic games start through their
  launcher, which has its own gamescope setting. Inside the gamescope session
  games don't get a second one.

## Themes

*Settings › Appearance › General › Theme* picks the desktop theme, *Settings ›
Fullscreen › Fullscreen theme* (also in fullscreen mode's own settings) the
fullscreen one. A theme applies as soon as it's picked; Cancel puts the old one
back. Two come with Playnite, **Ember** (warm charcoal, orange) and **Slate**
(graphite, teal), for both modes.

Windows Playnite's themes are WPF and can't run here (Settings names any it
finds). A theme for this port is a folder in
`~/.local/share/playnite/Themes/Desktop/` or `.../Themes/Fullscreen/`:

- `theme.yaml`, upstream's manifest, with `ThemeApiVersion: 3.0.0`:
  ```yaml
  Id: MyName_MyTheme
  Name: My Theme
  Author: Me
  Version: 1.0
  Mode: Desktop        # or Fullscreen
  ThemeApiVersion: 3.0.0
  ```
- `Theme.axaml`: Avalonia `<Styles>` (or a `<ResourceDictionary>`) that
  overrides colours by key. Leave a key out to keep the default; add
  `<Style Selector="…">` rules to restyle anything else. The built-in themes
  (`Themes/` next to the program) are complete examples.

Desktop keys (brushes): `PnBackground`, `PnWindowBackground`, `PnPanel`,
`PnPanelRaised`, `PnPopup`, `PnBar`, `PnBarLight`, `PnListBackground`,
`PnAccent`, `PnAccentHover`, `PnSelection`, `PnGlyph`, `PnGlyphHover`,
`PnTextDim`, `PnButton`, `PnButtonBorder`, `PnSeparator`, `PnTile`, `PnBadge`,
`PnToolChecked`, `PnBackdropShade` and `PnBannerShade` (gradients that fade a
game's background into the window).

Fullscreen keys (brushes): `FsBackground`, `FsHeader`, `FsPanel`,
`FsPanelBorder`, `FsSidebar`, `FsRow`, `FsTile`, `FsButton`, `FsSelection`,
`FsBadge`, `FsChip`, `FsFocus`, `FsGlyph`, `FsTextDim`, `FsPopup`,
`FsPopupHeader`, `FsInput`, `FsBackdropShade`, `FsDetailsShade`; font: `FsFont`.

Both: `SystemAccentColor` (and `SystemAccentColorDark1`–`3`, `Light1`–`3`)
colour the standard controls (check boxes, sliders). A theme that fails to load
leaves the default look and a notification with the reason.

## Add-ons

Add-ons are written against Playnite's SDK (`Playnite.SDK`), as on Windows,
but built for .NET 10, with Avalonia where upstream uses WPF (a settings view is
an Avalonia `UserControl`). Each one goes in its own folder in
`~/.local/share/playnite/Extensions` with its `extension.yaml` (upstream's
format: `Id`, `Name`, `Author`, `Version`, `Module`, `Type`), or install a
packed one with Settings › Add-ons › Install Add-on File… (`.pext`), or from
the add-on browser. Add-ons load when Playnite starts, so changes take effect at
the next start.

**Add-on browser** (Settings › Add-ons › Browse Add-ons…, or Extensions › Browse
Add-ons…) lists Windows Playnite's catalog, read from api.playnite.link only
when the browser is opened (`AddonCatalogUrl` in `playnite.config.json`).
Nearly all of those add-ons are made for Windows, so installing one first
downloads its package and checks it without loading it: one that uses WPF or
Windows Forms, a PowerShell script add-on, or one with no package for this SDK
is refused with the reason, and the browser remembers it. Add-on files
installed by hand get the same check.

What works:

- **Library plugins** join the other libraries: they're updated with them
  (Settings › Libraries can turn them off), and their games play, install and
  uninstall through the add-on's play, install and uninstall controllers.
- **Metadata plugins** are metadata sources, ordered and switched on in
  Settings › Metadata with the built-in ones.
- **Generic plugins** get the events (application started/stopped, library
  updated, game selected, starting — they can call a start off —, started,
  stopped, installed, uninstalled), add entries to the game menu and to the
  main menu's Extensions submenu, and can add play actions.
- **Sidebar and top panel**: an add-on's sidebar items appear under Library and
  Statistics (a button runs its action; a view replaces the library until you
  go back, with its progress bar), and its top panel items are buttons in the
  top panel. Icons can be an image file, an icon-font glyph or a control.
- **Search**: the add-on's global commands are in the search window (Ctrl+F,
  `#` for commands only), and its keyword searches (`Plugin.Searches`) run when
  what you type starts with the keyword (`sample quest`).
- **Controllers**: button presses and releases (to
  `OnDesktopControllerButtonStateChanged` on the desktop,
  `OnControllerButtonStateChanged` in fullscreen mode), connections and
  disconnections, and `GetConnectedControllers`.
- **Web views** (`IWebViewFactory`), for add-ons that sign in to a store: a
  window (`Open`, or `OpenDialog` to wait for it) or an offscreen view, with
  navigation, page source and text, scripts, and cookies, HttpOnly ones too.
  They use the system's WebKitGTK 4.1 (`webkit2gtk-4.1` package); cookies are
  kept between runs in Playnite's config folder (`webview`). `WindowHost` is
  null, and the per-request `ResourceLoadedCallback` isn't supported.
- **The API** (`IPlayniteAPI`): the database, notifications, paths, settings,
  emulation, the main view (selected games, select, filter presets, edit,
  search) and dialogs (messages, text input, file and folder pickers, item
  search, background work with a progress window, `CreateWindow`).
- **Settings**: Settings › Add-ons lists every add-on with its state, turns
  them on or off and shows why one didn't load; an add-on with settings gets its
  own page there (Save runs its `VerifySettings` first).

What doesn't: PowerShell script add-ons and custom theme elements. Add-ons made for Windows
Playnite load only if they don't use WPF or Windows Forms; otherwise
Settings › Add-ons says so, and the add-on needs a Linux build from its author.

Each add-on gets its own assembly load context: its own libraries come from its
folder, while the SDK, Avalonia and anything else Playnite ships are shared
(whatever version the add-on was built against), so their types match.

`source/Samples/SampleAddon` is a working example with all three kinds of plugin
in one module (menus, events, settings with a view, sidebar and top panel
items, search commands and a keyword search, a two-game library, a metadata
source). Build it with
`dotnet build source/Samples/SampleAddon` and copy
`bin/Debug/net10.0/SampleAddon.dll` and `extension.yaml` into a folder in
`Extensions`. Reference the SDK with `Private="false"` and set
`CopyLocalLockFileAssemblies` to false, so the add-on doesn't ship copies of
what Playnite provides.

## Install

**From a release** (x86-64, no .NET needed): download
`playnite-linux-<version>-x64.tar.gz` from the
[releases page](https://github.com/vmwhelan/playnite-linux/releases), then

```sh
tar xzf playnite-linux-*-x64.tar.gz
cd playnite-linux-*/
./install.sh                  # ./install.sh --uninstall removes it
```

Install SDL2 for controllers, umu-launcher or Wine for Windows games, and
WebKitGTK 4.1 (`webkit2gtk-4.1`) for add-ons that use web views. To update,
run a newer release's `install.sh`.

**From source:**

```sh
linux/install.sh              # build and install; run it again to update
linux/install.sh --uninstall  # remove the program (the library is kept)
```

This builds a self-contained copy (the installed app doesn't need .NET) into
`~/.local/opt/playnite` and adds **Playnite** to the start menu, with
*Fullscreen Mode* and *Desktop Mode* in its right-click menu. Pin it to the
taskbar or drag it to the desktop from there; `playnite` also works in a
terminal (`~/.local/bin`). Building needs the .NET 10 SDK, see below. The
library in `~/.local/share/playnite` isn't touched. Start-at-login, game
shortcuts on the desktop and a Sunshine app that started the development build
are switched to the installed copy (restart Sunshine to pick that up); the
originals are kept in `~/.local/share/playnite-install-backup`.

`linux/package.sh 0.1.0` makes a release download
(`artifacts/playnite-linux-0.1.0-x64.tar.gz`, with its `.sha256`): the
self-contained app, `install.sh`, the icon, this README and the license. The
version shows in Help › About.

## Build and run

Needs the .NET 10 SDK (`sudo pacman -S dotnet-sdk` or Microsoft's
`dotnet-install.sh`), SDL2 for controllers, umu-launcher or Wine for Windows
games, and WebKitGTK 4.1 (`webkit2gtk-4.1`) for add-ons that use web views.

```sh
linux/dev.sh build
linux/dev.sh test                 # core tests + headless UI smoke test
linux/dev.sh run                  # desktop mode
linux/dev.sh run --fullscreen     # fullscreen mode
linux/dev.sh run --user-data-dir /tmp/pn-test   # throwaway library
```

User data lives in `$XDG_DATA_HOME/playnite` (by default `~/.local/share/playnite`).
A file named `portable` next to the executable keeps data beside it instead.

Desktop keys: Enter plays (or installs), F2 edits, Delete removes, Insert adds a
game, F4 opens settings, F5 updates the library, Ctrl+F searches, F11 opens
fullscreen mode.

Fullscreen controls follow upstream (keyboard in brackets):

| Button | Keyboard | Action |
|---|---|---|
| D-pad / left stick | arrows | move |
| A | Enter | game details |
| X | Space | play or install; stops tracking a game that is starting or running |
| Start | M, Tab | game options |
| Back/View | F | filters and sorting |
| Y | Y, F3 | search |
| B | Esc | back; on the grid, clears a search or opens the main menu |
| Guide | F1 | main menu |
| LB / RB | Q / E | previous / next filter preset |
| LT / RT | Page Up / Page Down | page up / down |

In settings and filters, left and right change the selected row. In search,
letters can also be typed on a real keyboard.

If a launch never starts (the launcher failed quietly), use *Stop tracking*:
Playnite stops waiting. The game itself is never killed. While an install or
uninstall is waiting on Steam, the same button reads *Stop waiting*.

## Layout

| Project | What it is |
|---|---|
| `source/PlayniteSDK` | Plugin SDK, now on .NET 10 with Avalonia types instead of WPF |
| `source/Playnite.Core` | UI-free core: database, models, settings, emulation, launching, Linux platform code (`Linux/`), Steam and Lutris import (`Libraries/`) |
| `source/Playnite.UI` | Avalonia app, both modes (`Playnite.UI --fullscreen`) |
| `source/Tests/Playnite.Core.Tests` | Upstream's core tests on Linux, plus Linux tests in `Linux/` |
| `source/Tests/Playnite.UI.Snapshots` | Headless render of both modes and a real launch/tracking test |
| `source/Samples/SampleAddon` | Sample add-on (generic, library and metadata plugin), also loaded by the snapshot tests |

`Playnite.Core` compiles most of its sources in place from `source/Playnite`,
upstream's WPF library, so diffs against upstream stay readable. The original
WPF projects remain in the tree for reference but don't build on Linux.
`source/Playnite.Linux.slnx` contains only the projects that do.

## Porting decisions

- **Windows APIs.** WMI, the Registry, user32/kernel32 and WinForms calls were
  replaced with `/proc`, `/sys`, `systemctl`/`loginctl` and libc. Search for
  `Linux port:` comments to find every change made to upstream files.
- **Paths are case-sensitive.** Path comparison no longer ignores case, `\` is
  converted to `/`, and the Windows long-path (`\\?\`) handling is gone.
  Upstream tests that assume Windows paths are marked `[Platform("Win")]`, and
  each has a Linux counterpart in `Tests/Playnite.Core.Tests/Linux`.
- **Scripts are bash.** Game, emulator and play-action scripts run with bash
  instead of PowerShell. Script variables become environment variables, for
  example `PLAYNITE_GAME_NAME`, `PLAYNITE_GAME_INSTALL_DIR` and
  `PLAYNITE_SELECTED_ROM_FILE`. PowerShell script extensions aren't supported.
- **Libraries are built in, not plugins (yet).** The importers read local files
  only: Steam's `libraryfolders.vdf`, app manifests, `localconfig.vdf` and
  `shortcuts.vdf`; Lutris's `pga.db` and the itch app's `butler.db`, both opened
  read-only; and Heroic's `store_cache` and install lists. They need no
  accounts or network access. The one exception is opt-in: with a Steam Web API
  key, the Steam importer asks Steam for the account's owned games.
- **Metadata downloads only run on request.** Upstream reaches IGDB through
  its own proxy service; this port talks to the official IGDB API with your own
  free Twitch credentials instead of using that service. Downloads run when you
  choose *Download metadata*, or after library updates if you turn that on in
  Settings (off by default). The Steam
  importer uses upstream's Steam plugin id, so Windows libraries line up.
- **Upstream's theme assets are reused**: the IcoFont icon font, the Titillium
  Web font (fullscreen, SIL Open Font License) and the Playnite logo, copied from
  the upstream repo into `source/Playnite.UI/Assets`.
- **Linux-only settings** live under `"Linux"` in `config.json`; Windows
  Playnite ignores the key.
- **Lutris entries that just open a Steam shortcut are skipped.** Steam imports
  those itself, with the real game folder, so play time can be tracked.
- **GPL tools run only as external programs.** umu-launcher, Wine and Lutris
  are GPL, so they're executed, never linked or copied.
- **Offline by default.** Upstream's online services (updates and the rest)
  serve Windows builds and addons, so they're disabled. They can be configured
  in `playnite.config.json` next to the executable. The one exception is the
  add-on browser, which reads upstream's catalog when you open it.
- **Themes.** Theme API 3.0 is for Avalonia themes. WPF themes (2.x) are
  rejected by the version check.

## Known issues

- LiteDB 4.1.4 has a critical advisory (GHSA-3x49-g6rc-c284) about deserializing
  untrusted data. It matters only when opening a database file from someone
  else. Upstream stayed on v4 because of problems with v5. Moving to v5 means a
  one-way format upgrade and needs testing.
- Emulators are set up with custom profiles built from upstream's
  definitions; the definitions' built-in profiles (which find a Windows `.exe`
  in the installation folder) aren't used on Linux. Upstream's profiles that
  find games with PowerShell scripts (RPCS3's and Azahar's installed games,
  ScummVM, shadPS4, Vita3K) are left out; RPCS3 gets an `.iso` profile instead.
- Upstream's ROM checksum databases (No-Intro/Redump) aren't shipped, so
  scanned games are named from their file names.
- Icons can't yet be extracted from `.exe` files.
- The desktop grid isn't virtualized, so very large libraries will scroll slowly.
