using Playnite.Common;
using Playnite.Database;
using Playnite.Libraries;
using Playnite.SDK;
using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace Playnite.UI.Services
{
    /// <summary>
    /// Initializes the core (paths, logging, serialization, localization, settings,
    /// database) and owns the services both UI modes share.
    /// </summary>
    public sealed class PlayniteSession : PlayniteApplication, IDisposable
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        public LibraryService Library { get; private set; }
        public GameLauncher Launcher { get; private set; }
        public LibraryImporter Importer { get; private set; }
        public GameInstaller Installer { get; private set; }

        private PlayniteSession(ApplicationMode mode) : base(mode)
        {
        }

        private static bool environmentReady;

        /// <summary>Paths, logging and serialization, then the settings: everything before the library is opened.</summary>
        public static PlayniteSettings PrepareEnvironment(StartupOptions options)
        {
            if (!environmentReady)
            {
                if (!options.UserDataDir.IsNullOrEmpty())
                {
                    PlaynitePaths.UpdateUserDataDir(options.UserDataDir);
                }

                Directory.CreateDirectory(PlaynitePaths.ConfigRootPath);
                PlayniteSettings.ConfigureLogger();
                SDK.Data.Serialization.Init(new DataSerializer());
                SDK.Data.SQLite.Init((path, flags) => new Sqlite(path, flags));

                Localization.LoadSourceStrings(Path.Combine(PlaynitePaths.LocalizationsPath, PlaynitePaths.EngLocSourceFileName));
                ResourceProvider.SetGlobalProvider(new LocalizationResourceProvider());
                environmentReady = true;
            }

            var settings = PlayniteSettings.LoadSettings();
            Localization.SetLanguage(settings.Language);
            return settings;
        }

        public static PlayniteSession Start(StartupOptions options, SynchronizationContext uiContext)
        {
            var settings = PrepareEnvironment(options);

            var mode = options.Fullscreen || (settings.StartInFullscreen && !options.Desktop)
                ? ApplicationMode.Fullscreen
                : ApplicationMode.Desktop;
            var session = new PlayniteSession(mode)
            {
                AppSettings = settings,
                SyncContext = uiContext
            };

            if (settings.DatabasePath.IsNullOrEmpty())
            {
                settings.DatabasePath = GameDatabase.GetDefaultPath(PlaynitePaths.IsPortable, null);
                settings.SaveSettings();
            }

            // A fresh install (settings brought over from Windows Playnite have this set): the first-time setup
            // runs before anything is imported.
            session.IsFirstRun = !settings.FirstTimeWizardComplete;
            logger.Info($"Playnite for Linux {Playnite.Linux.AppInfo.Describe()}, data {PlaynitePaths.ConfigRootPath}, library {GameDatabase.GetFullDbPath(settings.DatabasePath)}");
            session.Database = new GameDatabase(settings.DatabasePath);
            session.Database.OpenDatabase();
            // Game.Platforms, .Source, .Genres... resolve their ids through this.
            SDK.Models.Game.DatabaseReference = session.Database;

            session.Library = new LibraryService(session.Database);
            settings.Linux.Apply();
            session.Importer = new LibraryImporter(session.Database, LibraryImporter.CreateDefaultLibraries(), () => settings.PlaytimeImportMode)
            {
                IsEnabled = id => settings.Linux.IsLibraryEnabled(id)
            };
            foreach (var steam in session.Importer.Libraries.OfType<SteamLibrary>())
            {
                steam.ApiKey = () => settings.Linux.SteamApiKey;
            }

            // A store imported from Heroic isn't listed again from Lutris's store connection.
            var heroic = session.Importer.Libraries.OfType<HeroicLibrary>().ToList();
            foreach (var lutris in session.Importer.Libraries.OfType<LutrisLibrary>())
            {
                lutris.SkipOwnedServices = () => heroic
                    .Where(a => a.LutrisService != null && a.IsAvailable && settings.Linux.IsLibraryEnabled(a.Id))
                    .Select(a => a.LutrisService);
            }

            session.Launcher = new GameLauncher(session.Database, session.Importer) { Settings = () => session.AppSettings, UiContext = uiContext };
            session.Installer = new GameInstaller(session.Database, session.Importer);
            return session;
        }

        /// <summary>The first-time setup hasn't run yet.</summary>
        public bool IsFirstRun { get; set; }

        public void SwitchMode(ApplicationMode mode)
        {
            Mode = mode;
        }

        public void Dispose()
        {
            try
            {
                AppSettings?.SaveSettings();
            }
            catch (Exception e)
            {
                logger.Error(e, "Failed to save settings.");
            }

            Database?.Dispose();
        }
    }

    /// <summary>Feeds SDK ResourceProvider.GetString (used by core and plugins) from the localization tables.</summary>
    internal sealed class LocalizationResourceProvider : IResourceProvider
    {
        public string GetString(string key) => Localization.GetString(key) ?? $"<!{key}!>";

        public object GetResource(string key) => Localization.GetString(key);
    }
}
