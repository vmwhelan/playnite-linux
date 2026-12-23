using CommunityToolkit.Mvvm.ComponentModel;
using Playnite.Database;
using Playnite.Libraries;
using Playnite.Linux;
using Playnite.Metadata;
using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;

using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace Playnite.UI.ViewModels
{
    public record SettingOption(string Label, object Value);

    /// <summary>One row of the settings window.</summary>
    public abstract partial class SettingItem : ObservableObject
    {
        public string Section { get; }
        public string Title { get; }
        public string Description { get; }
        public bool HasDescription => !Description.IsNullOrWhiteSpace();
        /// <summary>Starts a section in the desktop settings page.</summary>
        public bool IsFirstInSection { get; set; }

        /// <summary>Starts a section in fullscreen mode's settings list.</summary>
        public bool StartsFullscreenSection { get; set; }

        /// <summary>Shown greyed out while false (e.g. options of a switched-off feature).</summary>
        [ObservableProperty]
        private bool isEnabled = true;

        protected SettingItem(string section, string title, string description)
        {
            Section = section;
            Title = title;
            Description = description;
        }
    }

    /// <summary>A line of text (a search term), applied as it's typed.</summary>
    public partial class TextSetting : SettingItem
    {
        private readonly Action<string> apply;

        public string Placeholder { get; }

        [ObservableProperty]
        private string value;

        public TextSetting(string section, string title, string description, string current, string placeholder, Action<string> apply)
            : base(section, title, description)
        {
            this.apply = apply;
            Placeholder = placeholder;
            value = current;
        }

        partial void OnValueChanged(string value) => apply(string.IsNullOrWhiteSpace(value) ? null : value);
    }

    /// <summary>A number picked with a slider.</summary>
    public partial class NumberSetting : SettingItem
    {
        private readonly Action<double> apply;

        public double Minimum { get; }
        public double Maximum { get; }
        public double Tick { get; }
        public string Unit { get; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ValueText))]
        private double value;

        public string ValueText => $"{Value:0.##}{Unit}";

        public NumberSetting(string section, string title, string description, double minimum, double maximum, double tick, double current, Action<double> apply, string unit = "")
            : base(section, title, description)
        {
            Minimum = minimum;
            Maximum = maximum;
            Tick = tick;
            Unit = unit;
            this.apply = apply;
            value = Math.Clamp(current, minimum, maximum);
        }

        partial void OnValueChanged(double value)
        {
            var snapped = Math.Round(value / Tick) * Tick;
            if (snapped != value)
            {
                Value = snapped;
                return;
            }

            apply(value);
        }
    }

    /// <summary>
    /// One setting with a fixed set of choices. Desktop mode shows it as a drop-down (or a
    /// check box for on/off), fullscreen mode as a row changed with left/right. Changes apply
    /// to the settings right away; the desktop window's Cancel puts them back.
    /// </summary>
    public partial class ChoiceSetting : SettingItem
    {
        private readonly Action<object> apply;

        public IReadOnlyList<SettingOption> Options { get; }
        public bool IsToggle { get; private init; }
        public bool IsChoice => !IsToggle;

        /// <summary>Shown in fullscreen mode's settings list.</summary>
        public bool InFullscreen { get; set; } = true;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsOn))]
        private SettingOption selected;

        public bool IsOn
        {
            get => Selected?.Value is true;
            set => Selected = Options.FirstOrDefault(a => Equals(a.Value, value)) ?? Selected;
        }

        public ChoiceSetting(string section, string title, string description, IReadOnlyList<SettingOption> options, object current, Action<object> apply)
            : base(section, title, description)
        {
            Options = options;
            this.apply = apply;
            selected = options.FirstOrDefault(a => Equals(a.Value, current)) ?? options.FirstOrDefault();
        }

        public static ChoiceSetting Toggle(string section, string title, string description, bool current, Action<bool> apply)
        {
            return new ChoiceSetting(section, title, description,
                new[] { new SettingOption("On", true), new SettingOption("Off", false) },
                current, value => apply((bool)value))
            {
                IsToggle = true
            };
        }

        public event Action<SettingOption> Changed;

        partial void OnSelectedChanged(SettingOption value)
        {
            if (value != null)
            {
                apply(value.Value);
                Changed?.Invoke(value);
            }
        }

        /// <summary>Moves to the next/previous choice, wrapping around.</summary>
        public void Step(int direction)
        {
            if (Options.Count == 0)
            {
                return;
            }

            var index = Selected == null ? 0 : Options.ToList().IndexOf(Selected);
            Selected = Options[((index + direction) % Options.Count + Options.Count) % Options.Count];
        }
    }

    public record SettingsSection(string Title, IReadOnlyList<ChoiceSetting> Items);

    /// <summary>A page of the desktop settings window's tree, as in upstream.</summary>
    public partial class SettingsPage : ObservableObject
    {
        public string Title { get; }
        public IReadOnlyList<SettingItem> Items { get; }
        public IReadOnlyList<SettingsPage> Children { get; }

        /// <summary>A page with more than plain rows: "Libraries", "Metadata", "Sorting", "Exclusions", "Advanced".</summary>
        public string Extra { get; }

        public bool IsLibrariesPage => Extra == "Libraries";
        public bool IsMetadataPage => Extra == "Metadata";
        public bool IsSortingPage => Extra == "Sorting";
        public bool IsExclusionsPage => Extra == "Exclusions";
        public bool IsAdvancedPage => Extra == "Advanced";
        public bool IsBackupPage => Extra == "Backup";
        public bool IsAddonsPage => Extra == "Addons";
        public bool IsGamescopePage => Extra == "Gamescope";
        public bool IsAddonPage => Extra == "Addon";

        /// <summary>On an add-on's own page: its settings and their view.</summary>
        public AddonSettings Addon { get; init; }

        [ObservableProperty]
        private bool isExpanded = true;

        public SettingsPage(string title, IReadOnlyList<SettingItem> items, string extra = null, params SettingsPage[] children)
        {
            Title = title;
            Items = items ?? Array.Empty<SettingItem>();
            Extra = extra;
            Children = children;
            // Section headers, except one repeating the page title or on a page with a single section.
            var singleSection = Items.Select(a => a.Section).Distinct().Count() <= 1;
            for (var i = 0; i < Items.Count; i++)
            {
                var section = Items[i].Section;
                Items[i].IsFirstInSection = !singleSection && !string.Equals(section, title, StringComparison.OrdinalIgnoreCase) &&
                    (i == 0 || section != Items[i - 1].Section);
            }
        }

        public IEnumerable<SettingsPage> SelfAndDescendants() => new[] { this }.Concat(Children.SelectMany(a => a.SelfAndDescendants()));
    }

    public partial class SettingsViewModel : ObservableObject
    {
        public const string SectionGeneral = "General";
        public const string SectionFullscreen = "Fullscreen mode";
        public const string SectionLibrary = "Library";
        public const string SectionWindows = "Windows games";

        /// <summary>Where "start when I log in" writes; tests point it elsewhere.</summary>
        public static string AutostartPath { get; set; }

        private readonly PlayniteSettings settings;
        private readonly PlayniteSettings snapshot;
        private readonly GameDatabase database;

        /// <summary>The settings fullscreen mode shows (a flat list of choices).</summary>
        public IReadOnlyList<ChoiceSetting> Items { get; }
        public IReadOnlyList<SettingsSection> Sections { get; }

        /// <summary>The desktop window's page tree.</summary>
        public IReadOnlyList<SettingsPage> Pages { get; }

        [ObservableProperty]
        private SettingsPage selectedPage;

        public ObservableCollection<ImportExclusionItem> Exclusions { get; } = new();
        public bool HasExclusions => Exclusions.Count > 0;
        public string DataFolder => PlaynitePaths.ConfigRootPath;

        /// <summary>For a Sunshine application: start (or switch) Playnite in fullscreen mode.</summary>
        public string StreamStartCommand => Playnite.Linux.Autostart.GetCommand() + " --fullscreen";

        /// <summary>Sunshine's "undo" step: back to the desktop window.</summary>
        public string StreamEndCommand => Playnite.Linux.Autostart.GetCommand() + " --desktop";
        public string LibraryFolder => GameDatabase.GetFullDbPath(settings.DatabasePath);

        /// <summary>Where scheduled backups go (Settings › Backup); empty is ~/Documents/Playnite Backups.</summary>
        public string BackupFolder
        {
            get => settings.AutoBackupDir.IsNullOrWhiteSpace() ? Playnite.Linux.DataBackup.DefaultFolder : settings.AutoBackupDir;
            set
            {
                settings.AutoBackupDir = value.IsNullOrWhiteSpace() || value == Playnite.Linux.DataBackup.DefaultFolder ? null : value.Trim();
                OnPropertyChanged();
            }
        }

        public string LastBackupText => settings.LastAutoBackup == default ? "No scheduled backup yet." : $"Last scheduled backup: {settings.LastAutoBackup:g}";

        /// <summary>Metadata fields some source can fill (Steam Store, IGDB, LaunchBox, SteamGridDB); the rest have no source yet.</summary>
        public static readonly IReadOnlyDictionary<string, string> FieldSources = new Dictionary<string, string>
        {
            ["Description"] = "Steam Store, IGDB, LaunchBox",
            ["Genre"] = "Steam Store, IGDB, LaunchBox",
            ["Developer"] = "Steam Store, IGDB, LaunchBox",
            ["Publisher"] = "Steam Store, IGDB, LaunchBox",
            ["Feature"] = "Steam Store, IGDB, LaunchBox",
            ["ReleaseDate"] = "Steam Store, IGDB, LaunchBox",
            ["Links"] = "Steam Store, IGDB, LaunchBox",
            ["CoverImage"] = "Steam Store, IGDB, LaunchBox, SteamGridDB",
            ["BackgroundImage"] = "Steam Store, IGDB, LaunchBox, SteamGridDB",
            ["Icon"] = "SteamGridDB (Steam games also get theirs at import)",
            ["CriticScore"] = "Steam Store, IGDB",
            ["CommunityScore"] = "IGDB, LaunchBox",
            ["Tag"] = "IGDB (themes)",
            ["Series"] = "IGDB",
            ["AgeRating"] = "LaunchBox (ESRB)",
            ["Name"] = "Steam Store, IGDB, LaunchBox (off by default: with Replace it renames games to the source's name)",
            ["Platform"] = "Steam Store, IGDB, LaunchBox",
            ["Region"] = "IGDB (release regions)",
            ["InstallSize"] = "Measured from the install folder of installed games (no source has it)",
        };

        /// <summary>Why a field has no source, where that's known.</summary>
        public static readonly IReadOnlyDictionary<string, string> FieldsWithoutSource = new Dictionary<string, string>
        {
        };

        /// <summary>Set by the app: the metadata sources the Metadata page orders and sets up.</summary>
        public Playnite.UI.Services.MetadataSources Sources
        {
            get => sources;
            set
            {
                sources = value;
                RefreshSourceRows();
            }
        }

        private Playnite.UI.Services.MetadataSources sources;

        public ObservableCollection<MetadataSourceRow> SourceRows { get; } = new();
        public bool HasSources => SourceRows.Count > 0;

        private void RefreshSourceRows()
        {
            SourceRows.Clear();
            if (sources == null)
            {
                OnPropertyChanged(nameof(HasSources));
                return;
            }

            var order = sources.InOrder();
            for (var i = 0; i < order.Count; i++)
            {
                var source = order[i];
                SourceRows.Add(new MetadataSourceRow(source, i + 1, sources.IsEnabled(source), on =>
                {
                    var list = new List<string>(settings.Linux.DisabledMetadataSources ?? new List<string>());
                    list.Remove(source.Id);
                    if (!on)
                    {
                        list.Add(source.Id);
                    }

                    settings.Linux.DisabledMetadataSources = list;
                }, SourceStatus(source)));
            }

            OnPropertyChanged(nameof(HasSources));
            OnPropertyChanged(nameof(LaunchBoxStatus));
        }

        private string SourceStatus(IMetadataSource source) => source switch
        {
            SteamStoreMetadata => "No account needed. Best for games sold on Steam.",
            IgdbMetadata igdb => igdb.IsReady ? "Set up." : "Needs a Twitch developer client id and secret (below).",
            LaunchBoxMetadata box => box.IsReady ? $"Database downloaded {box.DatabaseDate:d}." : "Needs its database downloaded (below).",
            SteamGridDbMetadata grid => grid.IsReady ? "Set up. Covers, backgrounds and icons only." : "Needs a free API key (below). Covers, backgrounds and icons only.",
            _ => null
        };

        public void MoveSource(MetadataSourceRow row, int direction)
        {
            var ids = SourceRows.Select(a => a.Source.Id).ToList();
            var index = ids.IndexOf(row.Source.Id);
            var target = index + direction;
            if (index < 0 || target < 0 || target >= ids.Count)
            {
                return;
            }

            (ids[index], ids[target]) = (ids[target], ids[index]);
            settings.Linux.MetadataSourceOrder = ids;
            RefreshSourceRows();
        }

        public string IgdbClientId
        {
            get => settings.Linux.IgdbClientId;
            set
            {
                settings.Linux.IgdbClientId = value.IsNullOrWhiteSpace() ? null : value.Trim();
                OnPropertyChanged();
                RefreshSourceRows();
            }
        }

        public string IgdbClientSecret
        {
            get => settings.Linux.IgdbClientSecret;
            set
            {
                settings.Linux.IgdbClientSecret = value.IsNullOrWhiteSpace() ? null : value.Trim();
                OnPropertyChanged();
                RefreshSourceRows();
            }
        }

        [ObservableProperty]
        private string igdbStatus;

        public string SteamGridDbApiKey
        {
            get => settings.Linux.SteamGridDbApiKey;
            set
            {
                settings.Linux.SteamGridDbApiKey = value.IsNullOrWhiteSpace() ? null : value.Trim();
                OnPropertyChanged();
                RefreshSourceRows();
            }
        }

        [ObservableProperty]
        private string steamGridDbStatus;

        public async System.Threading.Tasks.Task TestSteamGridDb()
        {
            if (sources == null || !sources.SteamGridDb.IsReady)
            {
                SteamGridDbStatus = "Enter an API key first.";
                return;
            }

            SteamGridDbStatus = "Checking…";
            var error = await System.Threading.Tasks.Task.Run(sources.SteamGridDb.TestConnection);
            SteamGridDbStatus = error == null ? "Works." : "Didn't work: " + error;
        }

        public async System.Threading.Tasks.Task TestIgdb()
        {
            if (sources == null || !sources.Igdb.IsReady)
            {
                IgdbStatus = "Enter a client id and secret first.";
                return;
            }

            IgdbStatus = "Checking…";
            var error = await System.Threading.Tasks.Task.Run(sources.Igdb.TestConnection);
            IgdbStatus = error == null ? "Works." : "Didn't work: " + error;
        }

        public string LaunchBoxStatus => sources?.LaunchBox.IsReady == true
            ? $"Downloaded {sources.LaunchBox.DatabaseDate:g}. Download again to update it."
            : "Not downloaded yet. It's about 100 MB, from gamesdb.launchbox-app.com.";

        [ObservableProperty]
        private string launchBoxProgress;

        [ObservableProperty]
        private bool isDownloadingLaunchBox;

        private System.Threading.CancellationTokenSource launchBoxCancel;

        public async System.Threading.Tasks.Task DownloadLaunchBox()
        {
            if (sources == null || IsDownloadingLaunchBox)
            {
                launchBoxCancel?.Cancel();
                return;
            }

            IsDownloadingLaunchBox = true;
            launchBoxCancel = new System.Threading.CancellationTokenSource();
            var progress = new Progress<(string Stage, double Fraction)>(p => LaunchBoxProgress = $"{p.Stage}… {p.Fraction:P0}");
            try
            {
                await sources.LaunchBox.DownloadDatabase(progress, launchBoxCancel.Token);
                LaunchBoxProgress = "Done.";
            }
            catch (OperationCanceledException)
            {
                LaunchBoxProgress = "Stopped.";
            }
            catch (Exception e)
            {
                LogManager.GetLogger().Error(e, "LaunchBox database download failed");
                LaunchBoxProgress = "Failed: " + e.Message;
            }
            finally
            {
                IsDownloadingLaunchBox = false;
                RefreshSourceRows();
            }
        }

        public IReadOnlyList<ChoiceSetting> MetadataFields { get; }

        /// <summary>Upstream's web image search options (Edit Game › Media › Search the web).</summary>
        public IReadOnlyList<SettingItem> ImageSearchItems { get; }

        [ObservableProperty]
        private string sortingStatus;

        public string SteamApiKey
        {
            get => settings.Linux.SteamApiKey;
            set
            {
                settings.Linux.SteamApiKey = value.IsNullOrWhiteSpace() ? null : value.Trim();
                OnPropertyChanged();
            }
        }

        /// <summary>Words dropped from the start of automatic sorting names, one per line.</summary>
        public string SortingArticles
        {
            get => string.Join("\n", settings.GameSortingNameRemovedArticles ?? new List<string>());
            set
            {
                settings.GameSortingNameRemovedArticles = (value ?? string.Empty)
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                OnPropertyChanged();
            }
        }

        public SettingsViewModel(PlayniteSettings settings, LibraryImporter importer, GameDatabase database, IEnumerable<ProtonVersion> protonVersions = null,
            Playnite.UI.Services.AddonHost addons = null)
        {
            this.settings = settings;
            this.database = database;
            snapshot = settings.GetClone();
            var linux = settings.Linux;
            settings.MetadataSettings ??= MetadataDownloaderSettings.GetDefaultSettings();
            settings.GameSortingNameRemovedArticles ??= SortingNames.DefaultArticles.ToList();
            var libraries = importer?.Libraries ?? Enumerable.Empty<LocalLibraryPlugin>();
            ChoiceSetting Toggle(string section, string title, string description, bool current, Action<bool> apply, bool inFullscreen = true)
            {
                var item = ChoiceSetting.Toggle(section, title, description, current, apply);
                item.InFullscreen = inFullscreen;
                return item;
            }

            // General
            var startInFullscreen = Toggle(SectionGeneral, "Start in fullscreen mode", "Open fullscreen mode instead of the desktop window.",
                settings.StartInFullscreen, v => settings.StartInFullscreen = v);
            var afterLaunch = new ChoiceSetting(SectionGeneral, "After a game starts", "What the desktop window does once a game is running.",
                new[]
                {
                    new SettingOption("Do nothing", AfterLaunchOptions.None),
                    new SettingOption("Minimize Playnite", AfterLaunchOptions.Minimize),
                    new SettingOption("Close Playnite (play time isn't recorded)", AfterLaunchOptions.Close)
                },
                settings.AfterLaunch, v => settings.AfterLaunch = (AfterLaunchOptions)v);
            var afterClose = new ChoiceSetting(SectionGeneral, "After a game closes", "What the desktop window does when the last running game exits.",
                new[]
                {
                    new SettingOption("Do nothing", AfterGameCloseOptions.None),
                    new SettingOption("Restore Playnite", AfterGameCloseOptions.Restore),
                    new SettingOption("Exit Playnite", AfterGameCloseOptions.Exit)
                },
                // Every launch here comes from the UI, so "restore only if started from Playnite" is plain restore.
                settings.AfterGameClose == AfterGameCloseOptions.RestoreOnlyFromUI ? AfterGameCloseOptions.Restore : settings.AfterGameClose,
                v => settings.AfterGameClose = (AfterGameCloseOptions)v);
            var guide = Toggle(SectionGeneral, "Guide button opens fullscreen mode", "Pressing the controller's guide button in desktop mode switches to fullscreen.",
                settings.GuideControllerButtonSwitchesFullscreen, v => settings.GuideControllerButtonSwitchesFullscreen = v);
            var startOnBoot = Toggle(SectionGeneral, "Start Playnite when I log in", "Adds Playnite to your desktop's autostart programs.",
                settings.StartOnBoot, v => settings.StartOnBoot = v, inFullscreen: false);
            var startMinimized = Toggle(SectionGeneral, "Start minimized", null,
                settings.StartMinimized, v => settings.StartMinimized = v, inFullscreen: false);
            var trayHint = Playnite.UI.Services.TrayService.IsHostAvailable ? null : " Your desktop doesn't seem to show tray icons (on GNOME, install the AppIndicator extension).";
            var enableTray = Toggle(SectionGeneral, "Show the tray icon", "Click it to show Playnite; its menu plays recent and favorite games." + trayHint,
                settings.EnableTray, v => settings.EnableTray = v, inFullscreen: false);
            var closeToTray = Toggle(SectionGeneral, "Closing the window keeps Playnite in the tray", "Off: closing the window exits Playnite. Needs the tray icon.",
                settings.CloseToTray, v => settings.CloseToTray = v, inFullscreen: false);
            var minimizeToTray = Toggle(SectionGeneral, "Minimize to the tray", "Minimizing hides the window from the taskbar. Needs the tray icon.",
                settings.MinimizeToTray, v => settings.MinimizeToTray = v, inFullscreen: false);
            var quickLaunch = new ChoiceSetting(SectionGeneral, "Recent games in the tray menu", null,
                new[] { 0, 5, 10, 15, 20 }.Select(n => new SettingOption(n == 0 ? "None" : n.ToString(), n)).ToList(),
                new[] { 0, 5, 10, 15, 20 }.OrderBy(n => Math.Abs(n - settings.QuickLaunchItems)).First(), v => settings.QuickLaunchItems = (int)v);
            var systemTitleBar = Toggle(SectionGeneral, "Use the system title bar",
                "Off: the window buttons sit in Playnite's top panel, as on Windows. Turn on if moving or resizing the window misbehaves on your desktop. Applies after a restart.",
                settings.Linux.UseSystemTitleBar, v => settings.Linux.UseSystemTitleBar = v, inFullscreen: false);

            var updateCheck = new ChoiceSetting(SectionGeneral, "Check for updates",
                "Looks on GitHub for a newer release of Playnite for Linux and lets you know under the bell. About Playnite for Linux (main menu) can check any time.",
                new[]
                {
                    new SettingOption("Every time Playnite starts", UpdateCheckFrequency.OnEveryStartup),
                    new SettingOption("Once a day", UpdateCheckFrequency.OnceADay),
                    new SettingOption("Once a week", UpdateCheckFrequency.OnceAWeek),
                    new SettingOption("Off", UpdateCheckFrequency.Manually)
                },
                settings.CheckForProgramUpdates, v => settings.CheckForProgramUpdates = (UpdateCheckFrequency)v);

            // Fullscreen
            var fullscreenItems = new List<ChoiceSetting>
            {
                ThemeSetting(SectionFullscreen, ApplicationMode.Fullscreen, settings.Fullscreen.Theme, v => settings.Fullscreen.Theme = v),
                Toggle(SectionFullscreen, "Minimize after a game starts", "Hide fullscreen mode while you play; it comes back when the game exits.",
                    settings.Fullscreen.MinimizeAfterGameStartup, v => settings.Fullscreen.MinimizeAfterGameStartup = v),
                new ChoiceSetting(SectionFullscreen, "Columns", "Game tiles per row.",
                    Enumerable.Range(2, 9).Select(n => new SettingOption(n.ToString(), n)).ToList(),
                    Math.Clamp(settings.Fullscreen.Columns, 2, 10), v => settings.Fullscreen.Columns = (int)v),
                new ChoiceSetting(SectionFullscreen, "Rows", "Rows of tiles on screen.",
                    Enumerable.Range(1, 5).Select(n => new SettingOption(n.ToString(), n)).ToList(),
                    Math.Clamp(settings.Fullscreen.Rows, 1, 5), v => settings.Fullscreen.Rows = (int)v),
                Toggle(SectionFullscreen, "Show game titles", "Names under the tiles.",
                    settings.Fullscreen.ShowGameTitles, v => settings.Fullscreen.ShowGameTitles = v),
                Toggle(SectionFullscreen, "Darken games that aren't installed", null,
                    settings.Fullscreen.DarkenUninstalledGamesGrid, v => settings.Fullscreen.DarkenUninstalledGamesGrid = v),
                Toggle(SectionFullscreen, "Game background image", "Show the selected game's background behind the grid.",
                    settings.Fullscreen.EnableMainBackgroundImage, v => settings.Fullscreen.EnableMainBackgroundImage = v),
                Toggle(SectionFullscreen, "Show clock", null, settings.Fullscreen.ShowClock, v => settings.Fullscreen.ShowClock = v),
                Toggle(SectionFullscreen, "Show battery", "Only on devices with a battery.",
                    settings.Fullscreen.ShowBattery, v => settings.Fullscreen.ShowBattery = v),
                Toggle(SectionFullscreen, "Swap A and B", "Use B to confirm and A to go back, like Nintendo controllers.",
                    settings.Fullscreen.SwapConfirmCancelButtons, v => settings.Fullscreen.SwapConfirmCancelButtons = v),
            };

            // Library
            var updateFrequency = new ChoiceSetting(SectionLibrary, "Update library automatically", "When to look for newly installed and removed games.",
                new[]
                {
                    new SettingOption("Every time Playnite starts", LibraryUpdateCheckFrequency.OnEveryStartup),
                    new SettingOption("Once a day", LibraryUpdateCheckFrequency.OnceADay),
                    new SettingOption("Once a week", LibraryUpdateCheckFrequency.OnceAWeek),
                    new SettingOption("Only when I ask", LibraryUpdateCheckFrequency.Manually)
                },
                settings.CheckForLibraryUpdates, v => settings.CheckForLibraryUpdates = (LibraryUpdateCheckFrequency)v);
            var playtime = new ChoiceSetting(SectionLibrary, "Import play time", "Take play time recorded by Steam or Lutris.",
                new[]
                {
                    new SettingOption("Always (update existing games too)", PlaytimeImportMode.Always),
                    new SettingOption("Only for newly added games", PlaytimeImportMode.NewImportsOnly),
                    new SettingOption("Never", PlaytimeImportMode.Never)
                },
                settings.PlaytimeImportMode, v => settings.PlaytimeImportMode = (PlaytimeImportMode)v);
            var downloadMetadata = Toggle(SectionLibrary, "Download metadata for new games",
                "After a library update, get descriptions, genres and artwork for new games that have none, from the sources in Settings › Metadata.",
                settings.Linux.DownloadMetadataForNewGames, v => settings.Linux.DownloadMetadataForNewGames = v);
            var syncEsDe = Toggle(SectionLibrary, "Bring in ES-DE's game data",
                "On library updates, games in ES-DE's ROM folder get its play time, favorites, completed and hidden flags, scraped descriptions, and collections (as categories). Playnite never changes ES-DE's files.",
                settings.Linux.SyncEsDe, v => settings.Linux.SyncEsDe = v);
            var libraryToggles = libraries.Select(library =>
            {
                var id = library.Id;
                var through = library.Launcher == library.Name ? string.Empty : $" (through {library.Launcher})";
                var description = library is LutrisLibrary
                    ? "Lutris games, and games you own on stores connected in Lutris (GOG, Epic, EA app, Ubisoft Connect, Battle.net, Amazon, itch.io, Humble)."
                    : $"Include {library.Name} games in library updates{through}.";
                return Toggle(SectionLibrary, library.Name == "Heroic" ? "Import games added to Heroic" : $"Import {library.Name} games{through}",
                    library.IsAvailable ? description : $"{library.Launcher} isn't installed (or has no games yet).",
                    linux.IsLibraryEnabled(id), v => linux.SetLibraryEnabled(id, v));
            }).ToList();

            // Windows games
            var runner = new ChoiceSetting(SectionWindows, "Run Windows programs with",
                "For games you added yourself. Steam and Lutris games use their own settings.",
                new[]
                {
                    new SettingOption("Automatic (umu-run if installed, else Wine)", WindowsRunner.Auto),
                    new SettingOption(WithAvailability("umu-run (Proton)", "umu-run"), WindowsRunner.Umu),
                    new SettingOption(WithAvailability("Wine", "wine"), WindowsRunner.Wine)
                },
                linux.WindowsRunner, v => { settings.Linux.WindowsRunner = (WindowsRunner)v; settings.Linux.Apply(); });
            var proton = new ChoiceSetting(SectionWindows, "Proton version", "Used with umu-run.",
                GetProtonOptions(linux.ProtonPath, protonVersions ?? ProtonVersions.Find()),
                linux.ProtonPath.IsNullOrWhiteSpace() ? WindowsCompat.DefaultProtonPath : linux.ProtonPath,
                v => { settings.Linux.ProtonPath = (string)v; settings.Linux.Apply(); });

            Items = new[] { startInFullscreen, afterLaunch, afterClose, guide, startOnBoot, startMinimized }
                .Concat(fullscreenItems)
                .Concat(new[] { updateFrequency, playtime, downloadMetadata })
                .Concat(libraryToggles)
                .Concat(new[] { runner, proton })
                .Where(a => a.InFullscreen)
                .ToList();
            Sections = Items.GroupBy(a => a.Section).Select(g => new SettingsSection(g.Key, g.ToList())).ToList();
            foreach (var section in Sections)
            {
                section.Items[0].StartsFullscreenSection = true;
            }

            // Appearance (desktop only)
            var font = new ChoiceSetting("Font", "Font",
                "The desktop window's font (fullscreen mode keeps its own). Windows Playnite uses Trebuchet MS, one of Microsoft's free core fonts: on Arch or CachyOS install ttf-ms-fonts (AUR), on Debian or Ubuntu ttf-mscorefonts-installer, then pick it here.",
                FontOptions(SystemFontNames?.Invoke() ?? Array.Empty<string>()), linux.FontFamily ?? string.Empty, v => settings.Linux.FontFamily = (string)v);
            var theme = ThemeSetting("Theme", ApplicationMode.Desktop, settings.Theme, v => settings.Theme = v);
            const string Background = "Background image";
            var showBackground = Toggle(Background, "Show the selected game's background in the window", null,
                settings.ShowBackgroundImageOnWindow, v => settings.ShowBackgroundImageOnWindow = v);
            var blur = Toggle(Background, "Blur background", null, settings.BlurWindowBackgroundImage, v => settings.BlurWindowBackgroundImage = v);
            var blurAmount = new NumberSetting(Background, "Blur amount", null, 0, 100, 5, settings.BackgroundImageBlurAmount, v => settings.BackgroundImageBlurAmount = v);
            var darken = Toggle(Background, "Darken background", null, settings.DarkenWindowBackgroundImage, v => settings.DarkenWindowBackgroundImage = v);
            var darkAmount = new NumberSetting(Background, "Darken amount", null, 0, 100, 5, Math.Round(settings.BackgroundImageDarkAmount * 100),
                v => settings.BackgroundImageDarkAmount = (float)(v / 100), "%");
            var onGrid = Toggle(Background, "Also show it in Grid view", null, settings.ShowBackImageOnGridView, v => settings.ShowBackImageOnGridView = v);
            void UpdateBackgroundEnabled()
            {
                blur.IsEnabled = darken.IsEnabled = onGrid.IsEnabled = settings.ShowBackgroundImageOnWindow;
                blurAmount.IsEnabled = settings.ShowBackgroundImageOnWindow && settings.BlurWindowBackgroundImage;
                darkAmount.IsEnabled = settings.ShowBackgroundImageOnWindow && settings.DarkenWindowBackgroundImage;
            }

            showBackground.Changed += _ => UpdateBackgroundEnabled();
            blur.Changed += _ => UpdateBackgroundEnabled();
            darken.Changed += _ => UpdateBackgroundEnabled();
            UpdateBackgroundEnabled();

            const string Grid = "Grid view";
            var aspect = new ChoiceSetting(Grid, "Cover shape", "Width to height of the covers.",
                new[]
                {
                    new SettingOption("Portrait 3:4 (default)", "3:4"),
                    new SettingOption("Portrait 2:3 (Steam library)", "2:3"),
                    new SettingOption("Square 1:1", "1:1"),
                    new SettingOption("Landscape 16:9", "16:9"),
                    new SettingOption("Steam banner 92:43", "92:43")
                },
                $"{settings.GridItemWidthRatio}:{settings.GridItemHeightRatio}",
                v =>
                {
                    var parts = ((string)v).Split(':');
                    settings.GridItemWidthRatio = int.Parse(parts[0]);
                    settings.GridItemHeightRatio = int.Parse(parts[1]);
                });
            var gridItems = new List<SettingItem>
            {
                new NumberSetting(Grid, "Cover size", null, 100, 400, 10, settings.GridItemWidth, v => settings.GridItemWidth = v, " px"),
                aspect,
                new NumberSetting(Grid, "Spacing", null, 0, 40, 1, settings.GridItemSpacing, v => settings.GridItemSpacing = (int)v, " px"),
                Toggle(Grid, "Show names under covers", null, settings.ShowNamesUnderCovers, v => settings.ShowNamesUnderCovers = v),
                Toggle(Grid, "Show the name when there's no cover", null, settings.ShowNameEmptyCover, v => settings.ShowNameEmptyCover = v),
                Toggle(Grid, "Darken games that aren't installed", null, settings.DarkenUninstalledGamesGrid, v => settings.DarkenUninstalledGamesGrid = v),
                Toggle(Grid, "Item background", "A panel behind each cover.", settings.ShowGridItemBackground, v => settings.ShowGridItemBackground = v),
            };

            const string Fields = "Show these fields";
            var visibility = settings.DetailsVisibility;
            var detailsItems = new List<SettingItem>();
            void Field(string title, Func<bool> get, Action<bool> set) =>
                detailsItems.Add(Toggle(Fields, title, null, get(), set));
            Field("Library", () => visibility.Library, v => visibility.Library = v);
            Field("Time played", () => visibility.PlayTime, v => visibility.PlayTime = v);
            Field("Last played", () => visibility.LastPlayed, v => visibility.LastPlayed = v);
            Field("Recent activity", () => visibility.RecentActivity, v => visibility.RecentActivity = v);
            Field("Completion status", () => visibility.CompletionStatus, v => visibility.CompletionStatus = v);
            Field("Platform", () => visibility.Platform, v => visibility.Platform = v);
            Field("Genres", () => visibility.Genres, v => visibility.Genres = v);
            Field("Developers", () => visibility.Developers, v => visibility.Developers = v);
            Field("Publishers", () => visibility.Publishers, v => visibility.Publishers = v);
            Field("Release date", () => visibility.ReleaseDate, v => visibility.ReleaseDate = v);
            Field("Categories", () => visibility.Categories, v => visibility.Categories = v);
            Field("Features", () => visibility.Features, v => visibility.Features = v);
            Field("Tags", () => visibility.Tags, v => visibility.Tags = v);
            Field("Series", () => visibility.Series, v => visibility.Series = v);
            Field("Age rating", () => visibility.AgeRating, v => visibility.AgeRating = v);
            Field("Region", () => visibility.Region, v => visibility.Region = v);
            Field("Version", () => visibility.Version, v => visibility.Version = v);
            Field("Critic score", () => visibility.CriticScore, v => visibility.CriticScore = v);
            Field("Community score", () => visibility.CommunityScore, v => visibility.CommunityScore = v);
            Field("User score", () => visibility.UserScore, v => visibility.UserScore = v);
            Field("Install folder", () => visibility.InstallDirectory, v => visibility.InstallDirectory = v);
            Field("Install size", () => visibility.InstallSize, v => visibility.InstallSize = v);
            Field("Added", () => visibility.Added, v => visibility.Added = v);
            Field("Links", () => visibility.Links, v => visibility.Links = v);
            Field("Description", () => visibility.Description, v => visibility.Description = v);
            Field("Cover", () => visibility.CoverImage, v => visibility.CoverImage = v);
            Field("Background image", () => visibility.BackgroundImage, v => visibility.BackgroundImage = v);

            // Metadata
            var metadata = settings.MetadataSettings;
            MetadataFields = new (string Field, string Title)[]
            {
                ("Name", "Name"), ("Genre", "Genres"), ("ReleaseDate", "Release date"), ("Developer", "Developers"), ("Publisher", "Publishers"),
                ("Feature", "Features"), ("Tag", "Tags"), ("Description", "Description"), ("Links", "Links"), ("CriticScore", "Critic score"),
                ("CommunityScore", "Community score"), ("AgeRating", "Age rating"), ("Series", "Series"), ("Region", "Region"), ("Platform", "Platform"),
                ("CoverImage", "Cover image"), ("Icon", "Icon"), ("BackgroundImage", "Background image"), ("InstallSize", "Install size")
            }.Select(f =>
            {
                var fieldSettings = GetMetadataField(metadata, f.Field);
                var known = FieldSources.TryGetValue(f.Field, out var from);
                var item = Toggle("Fields", f.Title, known ? from : FieldsWithoutSource.TryGetValue(f.Field, out var why) ? why : "No source yet",
                    fieldSettings?.Import ?? false, v => { if (fieldSettings != null) { fieldSettings.Import = v; } });
                item.IsEnabled = known;
                return item;
            }).ToList();

            const string ImageSearch = "Web image search";
            const string Variables = "Empty uses the default. {Name}, {ReleaseYear}, {Platform}, {Developers} and {Publishers} are replaced with the game's.";
            ImageSearchItems = new List<SettingItem>
            {
                new TextSetting(ImageSearch, "Cover search term", Variables, settings.WebImageSarchCoverTerm, Playnite.Linux.WebImageSearch.DefaultTerm("cover"), v => settings.WebImageSarchCoverTerm = v),
                new TextSetting(ImageSearch, "Background search term", null, settings.WebImageSarchBackgroundTerm, Playnite.Linux.WebImageSearch.DefaultTerm("background"), v => settings.WebImageSarchBackgroundTerm = v),
                new TextSetting(ImageSearch, "Icon search term", null, settings.WebImageSarchIconTerm, Playnite.Linux.WebImageSearch.DefaultTerm("icon"), v => settings.WebImageSarchIconTerm = v),
                new ChoiceSetting(ImageSearch, "Safe search", "Bing's filter for adult images.",
                    new[]
                    {
                        new SettingOption("Moderate (default)", SafeSearchSettings.Default),
                        new SettingOption("Strict", SafeSearchSettings.On),
                        new SettingOption("Off", SafeSearchSettings.Off)
                    },
                    settings.WebImageSafeSearch, v => settings.WebImageSafeSearch = (SafeSearchSettings)v)
            };

            // Auto close clients
            const string AutoClose = "Auto close clients";
            var shutdown = settings.ClientAutoShutdown;
            var closeToggle = Toggle(AutoClose, "Close a game's launcher after the game exits", "Only when no other game from it is running.",
                shutdown.ShutdownClients, v => shutdown.ShutdownClients = v);
            var closeItems = new List<SettingItem>
            {
                closeToggle,
                new NumberSetting(AutoClose, "Wait before closing", null, 0, 600, 10, shutdown.GraceTimeout, v => shutdown.GraceTimeout = (uint)v, " s"),
                new NumberSetting(AutoClose, "Not after sessions shorter than", null, 0, 900, 10, shutdown.MinimalSessionTime, v => shutdown.MinimalSessionTime = (uint)v, " s"),
            };
            foreach (var library in libraries.Where(a => a.CanShutdownClient))
            {
                var id = library.Id;
                closeItems.Add(Toggle("Close these launchers", library.Name, null, shutdown.ShutdownPlugins?.Contains(id) == true, v =>
                {
                    shutdown.ShutdownPlugins ??= new List<Guid>();
                    shutdown.ShutdownPlugins.Remove(id);
                    if (v)
                    {
                        shutdown.ShutdownPlugins.Add(id);
                    }
                }));
            }

            void UpdateCloseEnabled()
            {
                foreach (var item in closeItems.Skip(1))
                {
                    item.IsEnabled = shutdown.ShutdownClients;
                }
            }

            closeToggle.Changed += _ => UpdateCloseEnabled();
            UpdateCloseEnabled();

            const string Sorting = "Sorting";
            var sortingItems = new List<SettingItem>
            {
                Toggle(Sorting, "Fill in sorting names automatically", "For games added by a library update. \"The Witcher 3\" sorts as \"Witcher 03\".",
                    settings.GameSortingNameAutofill, v => settings.GameSortingNameAutofill = v)
            };

            const string Controller = "Controller";
            var inputItems = new List<SettingItem>
            {
                guide,
                fullscreenItems.Last() // swap A/B
            };

            // Backup (upstream's automatic backup settings)
            const string SectionBackup = "Scheduled backups";
            var backupItems = new List<SettingItem>
            {
                Toggle(SectionBackup, "Back up automatically", "When Playnite starts and a backup is due, it saves your library and settings first (Back Up Data… in the main menu makes one now).",
                    settings.AutoBackupEnabled, v => settings.AutoBackupEnabled = v),
                new ChoiceSetting(SectionBackup, "How often", null,
                    new[] { new SettingOption("Once a day", AutoBackupFrequency.OnceADay), new SettingOption("Once a week", AutoBackupFrequency.OnceAWeek) },
                    settings.AutoBackupFrequency, v => settings.AutoBackupFrequency = (AutoBackupFrequency)v),
                new NumberSetting(SectionBackup, "Older backups to keep", "Besides the newest one; older scheduled backups in the folder are deleted.", 0, 50, 1,
                    settings.RotatingBackups, v => settings.RotatingBackups = (int)v),
                Toggle(SectionBackup, "Include game media", "Covers, backgrounds and icons (makes backups much bigger).",
                    settings.AutoBackupIncludeLibFiles, v => settings.AutoBackupIncludeLibFiles = v),
            };

            var gamescopeItems = GamescopeItems(settings.Linux);

            Pages = new List<SettingsPage>
            {
                new SettingsPage("General", new SettingItem[] { startInFullscreen, startOnBoot, startMinimized, enableTray, closeToTray, minimizeToTray, quickLaunch, systemTitleBar, updateCheck, afterLaunch, afterClose, playtime, downloadMetadata }),
                new SettingsPage("Appearance", Array.Empty<SettingItem>(), null,
                    new SettingsPage("General", new SettingItem[] { theme, font }),
                    new SettingsPage("Background", new SettingItem[] { showBackground, blur, blurAmount, darken, darkAmount, onGrid }),
                    new SettingsPage("Details View", detailsItems),
                    new SettingsPage("Grid View", gridItems)),
                new SettingsPage("Fullscreen", fullscreenItems.Take(fullscreenItems.Count - 1).ToList()),
                new SettingsPage("Libraries", new SettingItem[] { updateFrequency }.Concat(libraryToggles).Append(syncEsDe).ToList(), "Libraries"),
                new SettingsPage("Metadata", MetadataFields.Cast<SettingItem>().Concat(ImageSearchItems).ToList(), "Metadata"),
                new SettingsPage("Sorting", sortingItems, "Sorting"),
                new SettingsPage("Windows Games", new SettingItem[] { runner, proton }),
                new SettingsPage("Gamescope", gamescopeItems, "Gamescope"),
                new SettingsPage("Auto Close Clients", closeItems),
                new SettingsPage("Import Exclusion List", null, "Exclusions"),
                new SettingsPage("Input", inputItems.Select(a => a).ToList()),
                new SettingsPage("Backup", backupItems, "Backup"),
                AddonsPage(addons),
                new SettingsPage("Advanced", null, "Advanced"),
            };
            // Appearance opens on its first sub-page.
            selectedPage = Pages[0];
            ReloadExclusions();
        }

        internal static MetadataFieldSettings GetMetadataField(MetadataDownloaderSettings metadata, string field)
        {
            return typeof(MetadataDownloaderSettings).GetProperty(field)?.GetValue(metadata) as MetadataFieldSettings;
        }

        /// <summary>Whether a metadata field should be downloaded, per the Metadata page.</summary>
        public static bool IsMetadataFieldEnabled(PlayniteSettings settings, string field)
        {
            return settings.MetadataSettings == null || GetMetadataField(settings.MetadataSettings, field)?.Import != false;
        }

        public void SetAllMetadataFields(bool import)
        {
            foreach (var item in MetadataFields.Where(a => a.IsEnabled))
            {
                item.IsOn = import;
            }
        }

        public IEnumerable<SettingsPage> AllPages => Pages.SelectMany(a => a.SelfAndDescendants());

        partial void OnSelectedPageChanged(SettingsPage value)
        {
            // A parent page with no rows of its own shows its first child.
            if (value != null && value.Items.Count == 0 && value.Extra == null && value.Children.Count > 0)
            {
                SelectedPage = value.Children[0];
            }
        }

        private static string WithAvailability(string label, string program)
        {
            return WindowsCompat.FindInPath(program) == null ? $"{label} — not installed" : label;
        }

        public static IReadOnlyList<SettingOption> GetProtonOptions(string current, IEnumerable<ProtonVersion> found)
        {
            var options = new List<SettingOption> { new SettingOption("Latest Proton GE (umu-run downloads it)", WindowsCompat.DefaultProtonPath) };
            options.AddRange(found.Select(a => new SettingOption(a.Name, a.Path)));
            if (!current.IsNullOrWhiteSpace() && options.All(a => (string)a.Value != current))
            {
                options.Add(new SettingOption($"{current} (not found)", current));
            }

            return options;
        }

        private void ReloadExclusions()
        {
            Exclusions.Clear();
            foreach (var item in database.ImportExclusions.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                Exclusions.Add(item);
            }

            OnPropertyChanged(nameof(HasExclusions));
        }

        /// <summary>Lets a game removed with "keep out" come back on the next library update.</summary>
        public void AllowAgain(ImportExclusionItem item)
        {
            database.ImportExclusions.Remove(item.Id);
            ReloadExclusions();
        }

        /// <summary>Upstream's "Fill Sorting Name for games without one".</summary>
        public void FillSortingNames()
        {
            var count = SortingNames.FillMissing(database, settings.GameSortingNameRemovedArticles);
            SortingStatus = count == 0 ? "Every game already sorts by its name or has a sorting name." : $"Sorting names filled in for {count} games.";
        }

        /// <summary>Writes the settings to disk and applies the ones that live outside Playnite.</summary>
        public void Save()
        {
            EachAddon("save", a => a.EndEdit());
            settings.Linux.Apply();
            settings.SaveSettings();
            try
            {
                var path = AutostartPath ?? Autostart.FilePath;
                if (settings.StartOnBoot != Autostart.IsEnabled(path))
                {
                    Autostart.Set(settings.StartOnBoot, path: path);
                }
            }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
            {
                LogManager.GetLogger().Error(e, "Failed to update the autostart entry.");
            }
        }

        /// <summary>Puts every setting back the way it was when the window opened.</summary>
        /// <summary>The installed font families (the app sets this; tests give their own).</summary>
        public static Func<IReadOnlyCollection<string>> SystemFontNames { get; set; }

        public const string WindowsFont = "Trebuchet MS";

        /// <summary>Inter (built in), Windows Playnite's Trebuchet MS (marked if it isn't installed), then the installed fonts.</summary>
        public static List<SettingOption> FontOptions(IReadOnlyCollection<string> installed)
        {
            var options = new List<SettingOption>
            {
                new SettingOption("Inter (default)", string.Empty),
                new SettingOption(installed.Contains(WindowsFont, StringComparer.OrdinalIgnoreCase)
                    ? $"{WindowsFont} (Windows Playnite's font)"
                    : $"{WindowsFont} (Windows Playnite's font, not installed)", WindowsFont)
            };
            options.AddRange(installed
                .Where(a => !a.Equals(WindowsFont, StringComparison.OrdinalIgnoreCase) && !a.Equals("Inter", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(a => a, StringComparer.CurrentCultureIgnoreCase)
                .Select(a => new SettingOption(a, a)));
            return options;
        }

        /// <summary>Picks a theme for a mode; it applies right away, like the font.</summary>
        private static ChoiceSetting ThemeSetting(string section, ApplicationMode mode, string current, Action<string> apply)
        {
            var choices = Playnite.UI.Services.Themes.Available(mode);
            var folder = System.IO.Path.Combine(PlaynitePaths.ThemesUserDataPath, ThemeManager.GetThemeRootDir(mode));
            var description = $"Themes go in {folder}, one folder each with theme.yaml and Theme.axaml (the README explains the format).";
            var incompatible = Playnite.UI.Services.Themes.Incompatible(mode);
            if (incompatible.Count > 0)
            {
                description += $" Themes made for Windows Playnite can't be used here: {string.Join(", ", incompatible)}.";
            }

            var selected = choices.FirstOrDefault(a => a.Id == current) ?? choices[0];
            return new ChoiceSetting(section, mode == ApplicationMode.Desktop ? "Theme" : "Fullscreen theme", description,
                choices.Select(a => new SettingOption(a.Name, a.Id)).ToList(), selected.Id, v => apply((string)v));
        }

        private readonly List<AddonSettings> addonSettings = new();
        private Playnite.UI.Services.AddonHost addons;

        /// <summary>Settings › Add-ons: every add-on found, and a page for each one with settings.</summary>
        public IReadOnlyList<AddonRow> AddonRows { get; private set; } = Array.Empty<AddonRow>();

        public bool HasAddons => AddonRows.Count > 0;

        public string AddonsFolder => Playnite.UI.Services.AddonHost.UserFolder;

        [ObservableProperty]
        private string addonsStatus;

        private SettingsPage AddonsPage(Playnite.UI.Services.AddonHost addons)
        {
            this.addons = addons;
            var children = new List<SettingsPage>();
            if (addons != null)
            {
                AddonRows = addons.Installed.Select(a => new AddonRow(a, settings)).ToList();
                foreach (var plugin in addons.AllPlugins)
                {
                    if (addons.SettingsOf(plugin) is not var (pluginSettings, view))
                    {
                        continue;
                    }

                    try
                    {
                        pluginSettings.BeginEdit();
                    }
                    catch (Exception e)
                    {
                        LogManager.GetLogger().Error(e, $"{plugin.GetType().Name} failed to start editing its settings.");
                        continue;
                    }

                    if (view != null)
                    {
                        view.DataContext = pluginSettings;
                    }

                    var info = addons.Installed.First(a => a.Plugins.Contains(plugin));
                    var entry = new AddonSettings(plugin, pluginSettings, view);
                    addonSettings.Add(entry);
                    var title = Playnite.UI.Services.AddonHost.NameOf(plugin) ?? info.Name;
                    children.Add(new SettingsPage(title, null, "Addon") { Addon = entry });
                }
            }

            return new SettingsPage("Add-ons", null, "Addons", children.ToArray());
        }

        /// <summary>Asks each add-on whether its settings are valid; their complaints, empty when all are.</summary>
        public List<string> VerifyAddons()
        {
            var errors = new List<string>();
            foreach (var entry in addonSettings)
            {
                try
                {
                    if (!entry.Settings.VerifySettings(out var problems))
                    {
                        errors.AddRange((problems ?? new List<string>()).Select(a => $"{entry.Title}: {a}"));
                    }
                }
                catch (Exception e)
                {
                    errors.Add($"{entry.Title}: {e.Message}");
                }
            }

            return errors;
        }

        /// <summary>Installs an add-on package (.pext) into the add-ons folder; it's loaded the next time Playnite starts.</summary>
        public const string SectionGamescopeSession = "Gamescope session";
        public const string SectionGamescopeGames = "Games in gamescope";

        /// <summary>Settings › Gamescope: how the session runs, and whether (and how) games run in gamescope.</summary>
        private static List<SettingItem> GamescopeItems(LinuxSettings linux)
        {
            var session = linux.GamescopeSession ??= new GamescopeOptions();
            var games = linux.GamescopeGameOptions ??= new GamescopeOptions();
            var items = new List<SettingItem>
            {
                Resolution(SectionGamescopeSession, "Resolution", "What gamescope outputs. The display's own unless it's wrong for your TV.", "Display's own", session,
                    o => (o.OutputWidth, o.OutputHeight), (o, w, h) => { o.OutputWidth = w; o.OutputHeight = h; }),
                FrameLimit(SectionGamescopeSession, session),
                ChoiceSetting.Toggle(SectionGamescopeSession, "HDR", "For HDR displays (games need HDR support too).", session.Hdr, v => session.Hdr = v),
                ChoiceSetting.Toggle(SectionGamescopeSession, "Variable refresh rate", "Adaptive sync (FreeSync, G-Sync compatible) when the display supports it.", session.AdaptiveSync, v => session.AdaptiveSync = v),
                ChoiceSetting.Toggle(SectionGamescopeSession, "Performance overlay", "MangoHud's frame rate and usage overlay (needs MangoHud).", session.MangoApp, v => session.MangoApp = v),
                new TextSetting(SectionGamescopeSession, "Other gamescope options", "Added to gamescope's command line as typed (gamescope --help lists them).",
                    session.ExtraArguments, "e.g. -O HDMI-A-1", v => session.ExtraArguments = v),
            };

            var runGames = ChoiceSetting.Toggle(SectionGamescopeGames, "Run games in gamescope",
                "Games Playnite starts itself (Windows games, emulators, programs) open in their own gamescope window. Steam, Lutris and Heroic games start through their launcher, which has its own gamescope setting. Each game can choose otherwise in Edit Game › Advanced. Inside the gamescope session games never get their own.",
                linux.RunGamesInGamescope, v => linux.RunGamesInGamescope = v);
            items.Add(runGames);
            items.Add(Resolution(SectionGamescopeGames, "Window size", "The size of the game's gamescope window or screen.", "Display's own", games,
                o => (o.OutputWidth, o.OutputHeight), (o, w, h) => { o.OutputWidth = w; o.OutputHeight = h; }));
            items.Add(Resolution(SectionGamescopeGames, "Game resolution", "What games render at, scaled up to the window. Lower is faster.", "Same as the window", games,
                o => (o.GameWidth, o.GameHeight), (o, w, h) => { o.GameWidth = w; o.GameHeight = h; }));
            items.Add(new ChoiceSetting(SectionGamescopeGames, "Upscaling", "How a lower game resolution is scaled up.",
                new[]
                {
                    new SettingOption("Smooth (linear)", GamescopeFilter.Linear),
                    new SettingOption("AMD FSR (sharp)", GamescopeFilter.Fsr),
                    new SettingOption("NVIDIA Image Scaling", GamescopeFilter.Nis),
                    new SettingOption("Sharp pixels (nearest)", GamescopeFilter.Nearest),
                    new SettingOption("Pixel art", GamescopeFilter.Pixel)
                }, games.Filter, v => games.Filter = (GamescopeFilter)v));
            items.Add(new ChoiceSetting(SectionGamescopeGames, "Scaling", "How the picture fits the window.",
                new[]
                {
                    new SettingOption("Automatic", GamescopeScaler.Auto),
                    new SettingOption("Fit (keep the shape)", GamescopeScaler.Fit),
                    new SettingOption("Fill (crop)", GamescopeScaler.Fill),
                    new SettingOption("Stretch", GamescopeScaler.Stretch),
                    new SettingOption("Whole multiples only", GamescopeScaler.Integer)
                }, games.Scaler, v => games.Scaler = (GamescopeScaler)v));
            items.Add(FrameLimit(SectionGamescopeGames, games));
            items.Add(ChoiceSetting.Toggle(SectionGamescopeGames, "HDR", "For every game; a game with Enable HDR Support (Edit Game › Advanced) gets it anyway.", games.Hdr, v => games.Hdr = v));
            items.Add(ChoiceSetting.Toggle(SectionGamescopeGames, "Variable refresh rate", null, games.AdaptiveSync, v => games.AdaptiveSync = v));
            items.Add(ChoiceSetting.Toggle(SectionGamescopeGames, "Performance overlay", "MangoHud (needs MangoHud).", games.MangoApp, v => games.MangoApp = v));
            items.Add(new TextSetting(SectionGamescopeGames, "Other gamescope options", "Added to gamescope's command line as typed.",
                games.ExtraArguments, "e.g. -f", v => games.ExtraArguments = v));
            foreach (var item in items)
            {
                if (item is ChoiceSetting choice)
                {
                    choice.InFullscreen = false;
                }
            }

            return items;
        }

        private static ChoiceSetting Resolution(string section, string title, string description, string defaultName, GamescopeOptions options,
            Func<GamescopeOptions, (int, int)> get, Action<GamescopeOptions, int, int> set)
        {
            var sizes = new List<(int, int)> { (0, 0), (1280, 720), (1280, 800), (1600, 900), (1920, 1080), (1920, 1200), (2560, 1440), (3440, 1440), (3840, 2160) };
            var current = get(options);
            if (!sizes.Contains(current))
            {
                sizes.Add(current);
            }

            return new ChoiceSetting(section, title, description,
                sizes.Select(a => new SettingOption(a.Item1 == 0 ? defaultName : $"{a.Item1} × {a.Item2}", $"{a.Item1}x{a.Item2}")).ToList(),
                $"{current.Item1}x{current.Item2}",
                v =>
                {
                    var parts = ((string)v).Split('x');
                    set(options, int.Parse(parts[0]), int.Parse(parts[1]));
                });
        }

        private static ChoiceSetting FrameLimit(string section, GamescopeOptions options)
        {
            var limits = new List<int> { 0, 30, 40, 45, 60, 90, 120, 144, 165 };
            if (!limits.Contains(options.FrameLimit))
            {
                limits.Add(options.FrameLimit);
            }

            return new ChoiceSetting(section, "Frame limit", "Caps the frame rate (saves power and heat).",
                limits.Select(a => new SettingOption(a == 0 ? "None" : $"{a} fps", a)).ToList(), options.FrameLimit, v => options.FrameLimit = (int)v);
        }

        /// <summary>For Settings › Gamescope: whether gamescope is installed, and where Playnite runs.</summary>
        public string GamescopeStatus
        {
            get
            {
                var version = Gamescope.GetVersion();
                var installed = version == null
                    ? "gamescope isn't installed. Install the gamescope package to use these."
                    : $"gamescope {version} is installed.";
                return Gamescope.IsInside ? installed + " Playnite is running in a gamescope session now." : installed;
            }
        }

        public bool CanStartGamescopeSession => !Gamescope.IsInside && Gamescope.IsInstalled;

        [ObservableProperty]
        private string gamescopeLoginStatus = LoginStatus();

        public bool IsGamescopeOnLoginScreen => File.Exists(Gamescope.SessionFile);

        private static string LoginStatus() => File.Exists(Gamescope.SessionFile)
            ? "Playnite (Gamescope) is in the login screen's list of sessions (where you pick Plasma or another desktop). Pick it there to start straight into fullscreen mode. If your PC logs in by itself, you'll only see that list after logging out."
            : "Optional: Add to Login Screen puts Playnite (Gamescope) in the login screen's list of sessions, next to Plasma or your other desktops, for a PC that starts like a game console. It asks for your password. If your PC logs in by itself you won't see the login screen; use Start the Gamescope Session instead.";

        /// <summary>Adds (or removes) the login screen's session entry, with the administrator password (pkexec).</summary>
        public async System.Threading.Tasks.Task SetGamescopeOnLoginScreen(bool add)
        {
            var temp = Path.Combine(Path.GetTempPath(), $"playnite-gamescope-{Guid.NewGuid():N}.desktop");
            try
            {
                var info = new System.Diagnostics.ProcessStartInfo("pkexec") { UseShellExecute = false, RedirectStandardError = true };
                if (add)
                {
                    File.WriteAllText(temp, Gamescope.SessionEntry(Environment.ProcessPath));
                    foreach (var arg in new[] { "install", "-D", "-m", "644", temp, Gamescope.SessionFile })
                    {
                        info.ArgumentList.Add(arg);
                    }
                }
                else
                {
                    foreach (var arg in new[] { "rm", "-f", Gamescope.SessionFile })
                    {
                        info.ArgumentList.Add(arg);
                    }
                }

                using var process = System.Diagnostics.Process.Start(info);
                var error = await process.StandardError.ReadToEndAsync();
                await process.WaitForExitAsync();
                GamescopeLoginStatus = process.ExitCode == 0
                    ? LoginStatus()
                    : process.ExitCode is 126 or 127 ? "Not changed: the password wasn't given." : $"Not changed: {error.Trim()}";
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException)
            {
                GamescopeLoginStatus = $"Not changed: {e.Message} (pkexec is needed).";
            }
            finally
            {
                File.Delete(temp);
            }

            OnPropertyChanged(nameof(IsGamescopeOnLoginScreen));
        }

        /// <summary>The ids of the installed add-ons (loaded or not), for the add-on browser.</summary>
        public IEnumerable<string> InstalledAddonIds() => addons?.Installed.Select(a => a.Id) ?? Enumerable.Empty<string>();

        public void InstallAddonPackage(string path)
        {
            try
            {
                var check = Playnite.Linux.Addons.AddonCatalog.CheckPackage(path);
                if (!check.CanRun)
                {
                    AddonsStatus = $"{check.AddonName ?? System.IO.Path.GetFileNameWithoutExtension(path)} can't run here: {check.Message}";
                    return;
                }

                var result = Playnite.Plugins.ExtensionInstaller.InstallPackedExtension(path);
                var name = result.InstalledManifest?.Name ?? System.IO.Path.GetFileNameWithoutExtension(path);
                AddonsStatus = $"{name} {(result.Updated ? "updated" : "installed")}. Restart Playnite to load it.{(check.Message.IsNullOrEmpty() ? "" : " " + check.Message)}";
            }
            catch (Exception e)
            {
                LogManager.GetLogger().Error(e, $"Failed to install add-on package {path}");
                AddonsStatus = $"Couldn't install {System.IO.Path.GetFileName(path)}: {e.Message}";
            }
        }

        private void EachAddon(string what, Action<ISettings> action)
        {
            foreach (var entry in addonSettings)
            {
                try
                {
                    action(entry.Settings);
                }
                catch (Exception e)
                {
                    LogManager.GetLogger().Error(e, $"{entry.Title} failed to {what} its settings.");
                }
            }
        }

        public void Cancel()
        {
            EachAddon("cancel", a => a.CancelEdit());
            snapshot.CopyProperties(settings, diffOnly: false, acceptJsonIgnore: true);
            settings.Linux.Apply();
        }
    }

    /// <summary>An add-on's settings in Settings › Add-ons.</summary>
    public sealed class AddonSettings
    {
        public AddonSettings(Playnite.SDK.Plugins.Plugin plugin, ISettings settings, Avalonia.Controls.Control view)
        {
            Plugin = plugin;
            Settings = settings;
            View = view;
        }

        public Playnite.SDK.Plugins.Plugin Plugin { get; }
        public ISettings Settings { get; }
        /// <summary>The add-on's settings view; null when it has settings but no view.</summary>
        public Avalonia.Controls.Control View { get; }
        public bool HasNoView => View == null;
        public string Title => Playnite.UI.Services.AddonHost.NameOf(Plugin) ?? Plugin.GetType().Name;
    }

    /// <summary>A row of Settings › Add-ons.</summary>
    public partial class AddonRow : ObservableObject
    {
        private readonly PlayniteSettings settings;

        public Playnite.Linux.Addons.AddonInfo Info { get; }

        public AddonRow(Playnite.Linux.Addons.AddonInfo info, PlayniteSettings settings)
        {
            Info = info;
            this.settings = settings;
            isEnabled = settings.DisabledPlugins?.Contains(info.Id) != true;
        }

        public string Name => Info.Name;
        public string Details => string.Join(" · ", new[] { Info.Manifest.Version, Info.Manifest.Author.IsNullOrWhiteSpace() ? null : $"by {Info.Manifest.Author}", Info.Manifest.Type.ToString() }.Where(a => !a.IsNullOrWhiteSpace()));
        public string Status => Info.State switch
        {
            Playnite.Linux.Addons.AddonState.Loaded => "Loaded",
            Playnite.Linux.Addons.AddonState.Disabled => "Turned off",
            Playnite.Linux.Addons.AddonState.Unsupported => "Can't run here",
            _ => "Failed to load"
        };
        public bool IsProblem => Info.State is Playnite.Linux.Addons.AddonState.Failed or Playnite.Linux.Addons.AddonState.Unsupported;
        public string Reason => Info.Reason;
        public bool HasReason => !Info.Reason.IsNullOrWhiteSpace();
        public string Folder => Info.Manifest.DirectoryPath;

        /// <summary>Takes effect the next time Playnite starts (add-ons can't be unloaded while running).</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(RestartHint))]
        private bool isEnabled;

        public bool RestartHint => IsEnabled != (Info.State != Playnite.Linux.Addons.AddonState.Disabled);

        partial void OnIsEnabledChanged(bool value)
        {
            var list = new List<string>(settings.DisabledPlugins ?? new List<string>());
            list.Remove(Info.Id);
            if (!value)
            {
                list.Add(Info.Id);
            }

            settings.DisabledPlugins = list;
        }
    }

    /// <summary>A row of Settings › Metadata › Sources.</summary>
    public partial class MetadataSourceRow : ObservableObject
    {
        private readonly Action<bool> setOn;

        public IMetadataSource Source { get; }
        public string Name => Source.Name;
        public int Position { get; }
        public string Status { get; }

        [ObservableProperty]
        private bool isOn;

        public MetadataSourceRow(IMetadataSource source, int position, bool isOn, Action<bool> setOn, string status)
        {
            Source = source;
            Position = position;
            this.isOn = isOn;
            this.setOn = setOn;
            Status = status;
        }

        partial void OnIsOnChanged(bool value) => setOn(value);
    }
}
