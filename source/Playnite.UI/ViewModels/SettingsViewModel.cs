using CommunityToolkit.Mvvm.ComponentModel;
using Playnite.Database;
using Playnite.Libraries;
using Playnite.Linux;
using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace Playnite.UI.ViewModels
{
    public record SettingOption(string Label, object Value);

    /// <summary>
    /// One setting with a fixed set of choices. Desktop mode shows it as a drop-down,
    /// fullscreen mode as a row changed with left/right. Changes apply right away.
    /// </summary>
    public partial class ChoiceSetting : ObservableObject
    {
        private readonly Action<object> apply;

        public string Section { get; }
        public string Title { get; }
        public string Description { get; }
        public IReadOnlyList<SettingOption> Options { get; }
        public bool IsFirstInSection { get; set; }

        [ObservableProperty]
        private SettingOption selected;

        public ChoiceSetting(string section, string title, string description, IReadOnlyList<SettingOption> options, object current, Action<object> apply)
        {
            Section = section;
            Title = title;
            Description = description;
            Options = options;
            this.apply = apply;
            selected = options.FirstOrDefault(a => Equals(a.Value, current)) ?? options.FirstOrDefault();
        }

        public static ChoiceSetting Toggle(string section, string title, string description, bool current, Action<bool> apply)
        {
            return new ChoiceSetting(section, title, description,
                new[] { new SettingOption("On", true), new SettingOption("Off", false) },
                current, value => apply((bool)value));
        }

        partial void OnSelectedChanged(SettingOption value)
        {
            if (value != null)
            {
                apply(value.Value);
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

    public partial class SettingsViewModel : ObservableObject
    {
        public const string SectionGeneral = "General";
        public const string SectionFullscreen = "Fullscreen mode";
        public const string SectionLibrary = "Library";
        public const string SectionWindows = "Windows games";

        private readonly PlayniteSettings settings;
        private readonly GameDatabase database;

        public IReadOnlyList<ChoiceSetting> Items { get; }
        public IReadOnlyList<SettingsSection> Sections { get; }
        public ObservableCollection<ImportExclusionItem> Exclusions { get; } = new();
        public bool HasExclusions => Exclusions.Count > 0;
        public string DataFolder => PlaynitePaths.ConfigRootPath;
        public string LibraryFolder => GameDatabase.GetFullDbPath(settings.DatabasePath);

        public string SteamApiKey
        {
            get => settings.Linux.SteamApiKey;
            set
            {
                settings.Linux.SteamApiKey = value.IsNullOrWhiteSpace() ? null : value.Trim();
                OnPropertyChanged();
            }
        }

        public SettingsViewModel(PlayniteSettings settings, LibraryImporter importer, GameDatabase database, IEnumerable<ProtonVersion> protonVersions = null)
        {
            this.settings = settings;
            this.database = database;
            var linux = settings.Linux;

            var items = new List<ChoiceSetting>
            {
                ChoiceSetting.Toggle(SectionGeneral, "Start in fullscreen mode", "Open fullscreen mode instead of the desktop window.",
                    settings.StartInFullscreen, v => settings.StartInFullscreen = v),
                new ChoiceSetting(SectionGeneral, "After a game starts", "What the desktop window does once a game is running.",
                    new[]
                    {
                        new SettingOption("Do nothing", AfterLaunchOptions.None),
                        new SettingOption("Minimize Playnite", AfterLaunchOptions.Minimize),
                        new SettingOption("Close Playnite (play time isn't recorded)", AfterLaunchOptions.Close)
                    },
                    settings.AfterLaunch, v => settings.AfterLaunch = (AfterLaunchOptions)v),
                new ChoiceSetting(SectionGeneral, "After a game closes", "What the desktop window does when the last running game exits.",
                    new[]
                    {
                        new SettingOption("Do nothing", AfterGameCloseOptions.None),
                        new SettingOption("Restore Playnite", AfterGameCloseOptions.Restore),
                        new SettingOption("Exit Playnite", AfterGameCloseOptions.Exit)
                    },
                    // Every launch here comes from the UI, so "restore only if started from Playnite" is plain restore.
                    settings.AfterGameClose == AfterGameCloseOptions.RestoreOnlyFromUI ? AfterGameCloseOptions.Restore : settings.AfterGameClose,
                    v => settings.AfterGameClose = (AfterGameCloseOptions)v),
                ChoiceSetting.Toggle(SectionGeneral, "Guide button opens fullscreen mode", "Pressing the controller's guide button in desktop mode switches to fullscreen.",
                    settings.GuideControllerButtonSwitchesFullscreen, v => settings.GuideControllerButtonSwitchesFullscreen = v),

                ChoiceSetting.Toggle(SectionFullscreen, "Minimize after a game starts", "Hide fullscreen mode while you play; it comes back when the game exits.",
                    settings.Fullscreen.MinimizeAfterGameStartup, v => settings.Fullscreen.MinimizeAfterGameStartup = v),
                new ChoiceSetting(SectionFullscreen, "Columns", "Game tiles per row.",
                    Enumerable.Range(2, 9).Select(n => new SettingOption(n.ToString(), n)).ToList(),
                    Math.Clamp(settings.Fullscreen.Columns, 2, 10), v => settings.Fullscreen.Columns = (int)v),
                new ChoiceSetting(SectionFullscreen, "Rows", "Rows of tiles on screen.",
                    Enumerable.Range(1, 5).Select(n => new SettingOption(n.ToString(), n)).ToList(),
                    Math.Clamp(settings.Fullscreen.Rows, 1, 5), v => settings.Fullscreen.Rows = (int)v),
                ChoiceSetting.Toggle(SectionFullscreen, "Show game titles", "Names under the tiles.",
                    settings.Fullscreen.ShowGameTitles, v => settings.Fullscreen.ShowGameTitles = v),
                ChoiceSetting.Toggle(SectionFullscreen, "Darken games that aren't installed", null,
                    settings.Fullscreen.DarkenUninstalledGamesGrid, v => settings.Fullscreen.DarkenUninstalledGamesGrid = v),
                ChoiceSetting.Toggle(SectionFullscreen, "Game background image", "Show the selected game's background behind the grid.",
                    settings.Fullscreen.EnableMainBackgroundImage, v => settings.Fullscreen.EnableMainBackgroundImage = v),
                ChoiceSetting.Toggle(SectionFullscreen, "Show clock", null, settings.Fullscreen.ShowClock, v => settings.Fullscreen.ShowClock = v),
                ChoiceSetting.Toggle(SectionFullscreen, "Show battery", "Only on devices with a battery.",
                    settings.Fullscreen.ShowBattery, v => settings.Fullscreen.ShowBattery = v),

                new ChoiceSetting(SectionLibrary, "Update library automatically", "When to look for newly installed and removed games.",
                    new[]
                    {
                        new SettingOption("Every time Playnite starts", LibraryUpdateCheckFrequency.OnEveryStartup),
                        new SettingOption("Once a day", LibraryUpdateCheckFrequency.OnceADay),
                        new SettingOption("Once a week", LibraryUpdateCheckFrequency.OnceAWeek),
                        new SettingOption("Only when I ask", LibraryUpdateCheckFrequency.Manually)
                    },
                    settings.CheckForLibraryUpdates, v => settings.CheckForLibraryUpdates = (LibraryUpdateCheckFrequency)v),
                new ChoiceSetting(SectionLibrary, "Import play time", "Take play time recorded by Steam or Lutris.",
                    new[]
                    {
                        new SettingOption("Always (update existing games too)", PlaytimeImportMode.Always),
                        new SettingOption("Only for newly added games", PlaytimeImportMode.NewImportsOnly),
                        new SettingOption("Never", PlaytimeImportMode.Never)
                    },
                    settings.PlaytimeImportMode, v => settings.PlaytimeImportMode = (PlaytimeImportMode)v),
                ChoiceSetting.Toggle(SectionLibrary, "Download metadata for new games",
                    "After a library update, get descriptions, genres and artwork from the Steam Store for games that have none.",
                    settings.Linux.DownloadMetadataForNewGames, v => settings.Linux.DownloadMetadataForNewGames = v),
            };

            foreach (var library in importer?.Libraries ?? Enumerable.Empty<LocalLibraryPlugin>())
            {
                var id = library.Id;
                items.Add(ChoiceSetting.Toggle(SectionLibrary, $"Import {library.Name} games",
                    library.IsAvailable ? $"Include {library.Name} in library updates." : $"{library.Name} isn't installed.",
                    linux.IsLibraryEnabled(id), v => linux.SetLibraryEnabled(id, v)));
            }

            items.Add(new ChoiceSetting(SectionWindows, "Run Windows programs with",
                "For games you added yourself. Steam and Lutris games use their own settings.",
                new[]
                {
                    new SettingOption("Automatic (umu-run if installed, else Wine)", WindowsRunner.Auto),
                    new SettingOption(WithAvailability("umu-run (Proton)", "umu-run"), WindowsRunner.Umu),
                    new SettingOption(WithAvailability("Wine", "wine"), WindowsRunner.Wine)
                },
                linux.WindowsRunner, v => { linux.WindowsRunner = (WindowsRunner)v; linux.Apply(); }));
            items.Add(new ChoiceSetting(SectionWindows, "Proton version", "Used with umu-run.",
                GetProtonOptions(linux.ProtonPath, protonVersions ?? ProtonVersions.Find()),
                linux.ProtonPath.IsNullOrWhiteSpace() ? WindowsCompat.DefaultProtonPath : linux.ProtonPath,
                v => { linux.ProtonPath = (string)v; linux.Apply(); }));

            Items = items;
            Sections = items.GroupBy(a => a.Section).Select(g => new SettingsSection(g.Key, g.ToList())).ToList();
            foreach (var section in Sections)
            {
                section.Items[0].IsFirstInSection = true;
            }

            ReloadExclusions();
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

        public void Save()
        {
            settings.Linux.Apply();
            settings.SaveSettings();
        }
    }
}
