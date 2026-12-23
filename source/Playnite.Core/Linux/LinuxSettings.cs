using Playnite.SDK;
using System;
using System.Collections.Generic;

namespace Playnite.Linux
{
    /// <summary>
    /// Settings that only exist in the Linux port. Stored in config.json under "Linux";
    /// Windows Playnite ignores the key.
    /// </summary>
    public class LinuxSettings : ObservableObject
    {
        private WindowsRunner windowsRunner = WindowsRunner.Auto;
        public WindowsRunner WindowsRunner
        {
            get => windowsRunner;
            set
            {
                windowsRunner = value;
                OnPropertyChanged();
            }
        }

        private string protonPath = WindowsCompat.DefaultProtonPath;
        /// <summary>PROTONPATH for umu-run: a Proton folder, or "GE-Proton" for the latest Proton GE.</summary>
        public string ProtonPath
        {
            get => protonPath;
            set
            {
                protonPath = value;
                OnPropertyChanged();
            }
        }

        private List<Guid> disabledLibraries = new List<Guid>();
        /// <summary>Built-in libraries (by plugin id) that library updates skip.</summary>
        public List<Guid> DisabledLibraries
        {
            get => disabledLibraries;
            set
            {
                disabledLibraries = value ?? new List<Guid>();
                OnPropertyChanged();
            }
        }

        private string steamApiKey;
        /// <summary>
        /// Optional Steam Web API key. When set, library updates also list owned games that
        /// aren't installed. Without a key Playnite makes no Steam web requests.
        /// </summary>
        public string SteamApiKey
        {
            get => steamApiKey;
            set
            {
                steamApiKey = value;
                OnPropertyChanged();
            }
        }

        private string igdbClientId;
        /// <summary>Twitch developer application client id, for IGDB metadata.</summary>
        public string IgdbClientId
        {
            get => igdbClientId;
            set
            {
                igdbClientId = value;
                OnPropertyChanged();
            }
        }

        private string igdbClientSecret;
        /// <summary>Twitch developer application client secret, for IGDB metadata. Never logged.</summary>
        public string IgdbClientSecret
        {
            get => igdbClientSecret;
            set
            {
                igdbClientSecret = value;
                OnPropertyChanged();
            }
        }

        private string steamGridDbApiKey;
        /// <summary>SteamGridDB API key, for artwork. Never logged.</summary>
        public string SteamGridDbApiKey
        {
            get => steamGridDbApiKey;
            set
            {
                steamGridDbApiKey = value;
                OnPropertyChanged();
            }
        }

        private List<string> metadataSourceOrder = new List<string> { "steam", "igdb", "launchbox", "steamgriddb" };
        /// <summary>Metadata sources by id, highest priority first.</summary>
        public List<string> MetadataSourceOrder
        {
            get => metadataSourceOrder;
            set
            {
                metadataSourceOrder = value ?? new List<string>();
                OnPropertyChanged();
            }
        }

        private Dictionary<string, string> metadataFieldSources = new Dictionary<string, string>();
        /// <summary>Download Metadata: per field, the source asked first (field name → source id); missing means the usual order.</summary>
        public Dictionary<string, string> MetadataFieldSources
        {
            get => metadataFieldSources;
            set
            {
                metadataFieldSources = value ?? new Dictionary<string, string>();
                OnPropertyChanged();
            }
        }

        private List<string> disabledMetadataSources = new List<string>();
        /// <summary>Metadata sources (by id) switched off.</summary>
        public List<string> DisabledMetadataSources
        {
            get => disabledMetadataSources;
            set
            {
                disabledMetadataSources = value ?? new List<string>();
                OnPropertyChanged();
            }
        }

        private double detailsListWidth = 300;
        /// <summary>Width of the game list in the desktop Details view (dragged by the user).</summary>
        public double DetailsListWidth
        {
            get => detailsListWidth;
            set
            {
                detailsListWidth = value;
                OnPropertyChanged();
            }
        }

        /// <summary>The desktop window opens maximized (it remembers whether it was left maximized).</summary>
        public bool DesktopWindowMaximized { get; set; } = true;

        private bool useSystemTitleBar;
        /// <summary>
        /// Use the desktop's own title bar instead of Playnite's (window buttons in the top panel,
        /// as upstream on Windows). Takes effect on the next start.
        /// </summary>
        public bool UseSystemTitleBar
        {
            get => useSystemTitleBar;
            set
            {
                useSystemTitleBar = value;
                OnPropertyChanged();
            }
        }

        private bool downloadMetadataForNewGames;
        /// <summary>After a library update, fetch metadata from the Steam Store for games that have none.</summary>
        public bool DownloadMetadataForNewGames
        {
            get => downloadMetadataForNewGames;
            set
            {
                downloadMetadataForNewGames = value;
                OnPropertyChanged();
            }
        }

        private bool syncEsDe = true;
        /// <summary>Bring in ES-DE's play history, favorites, scraped info and collections for its games on library updates.</summary>
        public bool SyncEsDe
        {
            get => syncEsDe;
            set
            {
                syncEsDe = value;
                OnPropertyChanged();
            }
        }

        private string fontFamily;
        /// <summary>
        /// The desktop font; null is the built-in Inter. Upstream's own FontFamilyName (Trebuchet MS) isn't used, so
        /// settings brought over from Windows don't switch fonts by themselves.
        /// </summary>
        public string FontFamily
        {
            get => fontFamily;
            set
            {
                fontFamily = string.IsNullOrWhiteSpace(value) ? null : value;
                OnPropertyChanged();
            }
        }

        private Dictionary<string, List<string>> pinnedGroups = new Dictionary<string, List<string>>();
        /// <summary>Groups pinned to the top, by grouping field name, in pin order (group keys).</summary>
        public Dictionary<string, List<string>> PinnedGroups
        {
            get => pinnedGroups;
            set
            {
                pinnedGroups = value ?? new Dictionary<string, List<string>>();
                OnPropertyChanged();
            }
        }

        private GamescopeOptions gamescopeSession = new GamescopeOptions();
        /// <summary>How the gamescope session (Playnite's fullscreen mode in gamescope) runs.</summary>
        public GamescopeOptions GamescopeSession
        {
            get => gamescopeSession;
            set
            {
                gamescopeSession = value ?? new GamescopeOptions();
                OnPropertyChanged();
            }
        }

        private bool runGamesInGamescope;
        /// <summary>Start games Playnite runs itself (Windows games, emulators, programs) in gamescope.</summary>
        public bool RunGamesInGamescope
        {
            get => runGamesInGamescope;
            set
            {
                runGamesInGamescope = value;
                OnPropertyChanged();
            }
        }

        private GamescopeOptions gamescopeGameOptions = new GamescopeOptions();
        /// <summary>How games run in gamescope.</summary>
        public GamescopeOptions GamescopeGameOptions
        {
            get => gamescopeGameOptions;
            set
            {
                gamescopeGameOptions = value ?? new GamescopeOptions();
                OnPropertyChanged();
            }
        }

        private Dictionary<Guid, bool> gamescopeGames = new Dictionary<Guid, bool>();
        /// <summary>Games with their own choice (Edit Game › Advanced): true always in gamescope, false never.</summary>
        public Dictionary<Guid, bool> GamescopeGames
        {
            get => gamescopeGames;
            set
            {
                gamescopeGames = value ?? new Dictionary<Guid, bool>();
                OnPropertyChanged();
            }
        }

        public bool IsLibraryEnabled(Guid pluginId) => !DisabledLibraries.Contains(pluginId);

        public void SetLibraryEnabled(Guid pluginId, bool enabled)
        {
            var list = new List<Guid>(DisabledLibraries);
            list.Remove(pluginId);
            if (!enabled)
            {
                list.Add(pluginId);
            }

            DisabledLibraries = list;
        }

        /// <summary>Applies the runner settings to the process-wide launcher.</summary>
        public void Apply()
        {
            WindowsCompat.Runner = WindowsRunner;
            WindowsCompat.ProtonPath = ProtonPath.IsNullOrWhiteSpace() ? WindowsCompat.DefaultProtonPath : ProtonPath;
            Gamescope.Settings = this;
        }
    }
}
