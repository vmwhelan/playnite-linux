using Avalonia.Threading;
using Playnite.API;
using Playnite.Database;
using Playnite.Emulators;
using Playnite.Linux.Addons;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using Playnite.UI.ViewModels;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Playnite.UI.Services
{
    /// <summary>
    /// The add-ons of this session: loads them, gives them the Playnite API, adds their libraries and metadata
    /// sources to the others and passes them Playnite's events. A failing add-on is logged and skipped, never
    /// allowed to stop Playnite.
    /// </summary>
    public sealed class AddonHost : IAddons, IDisposable
    {
        public ILogger Log { get; } = LogManager.GetLogger();

        private readonly PlayniteSession session;

        public LibraryViewModel Library { get; }
        public IAddonUi Ui { get; set; }
        public GameDatabase Database => session.Database;
        private PlayniteSettings Settings => session.AppSettings;

        public AddonMainView MainView { get; }
        public IGameDatabaseAPI DatabaseApi { get; }
        public AddonDialogs Dialogs { get; }
        public IPlaynitePathsAPI Paths { get; } = new PlaynitePathsAPI();
        public INotificationsAPI Notifications => Library.Notifications;
        public IPlayniteInfoAPI Info { get; } = new PlayniteInfoAPI();
        public IWebViewFactory WebViews { get; } = new AddonWebViews();
        public Playnite.SDK.IResourceProvider Resources { get; } = new LocalizationResourceProvider();
        public PlayniteUriHandler UriHandler { get; } = new PlayniteUriHandler();
        public IPlayniteSettingsAPI SettingsApi { get; }
        public IEmulationAPI Emulation { get; } = new Emulation();

        /// <summary>Every add-on found, loaded or not (Settings › Add-ons).</summary>
        public List<AddonInfo> Installed { get; private set; } = new();

        public IEnumerable<Plugin> AllPlugins => Installed.Where(a => a.State == AddonState.Loaded).SelectMany(a => a.Plugins);
        public List<AddonLibrary> Libraries { get; } = new();
        public List<AddonMetadataSource> MetadataSources { get; } = new();

        /// <summary>The Extensions folder for add-ons the user installs.</summary>
        public static string UserFolder => PlaynitePaths.ExtensionsUserDataPath;

        public AddonHost(PlayniteSession session, LibraryViewModel library)
        {
            this.session = session;
            Library = library;
            MainView = new AddonMainView(this);
            Dialogs = new AddonDialogs(this);
            DatabaseApi = new DatabaseAPI(session.Database);
            SettingsApi = new PlayniteSettingsAPI(session.AppSettings, session.Database);
        }

        List<string> IAddons.DisabledAddons => Settings.DisabledPlugins ?? new List<string>();
        List<string> IAddons.Addons => Installed.Where(a => a.State == AddonState.Loaded).Select(a => a.Id).ToList();
        List<Plugin> IAddons.Plugins => AllPlugins.ToList();

        /// <summary>Finds and loads the add-ons; their libraries join the importer.</summary>
        public void Load()
        {
            try
            {
                System.IO.Directory.CreateDirectory(UserFolder);
                System.IO.Directory.CreateDirectory(PlaynitePaths.ExtensionsDataPath);
            }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
            {
                Log.Error(e, "Failed to create the add-on folders.");
            }

            var disabled = new HashSet<string>(Settings.DisabledPlugins ?? new List<string>());
            var developerPaths = Settings.DevelExtenions?.Where(a => a.Selected == true).Select(a => a.Item).ToList();
            Installed = new AddonLoader().LoadAll(disabled, manifest => new AddonApi(this, manifest), developerPaths);
            foreach (var plugin in AllPlugins)
            {
                switch (plugin)
                {
                    case LibraryPlugin libraryPlugin:
                        Libraries.Add(new AddonLibrary(libraryPlugin) { UpdateGame = UpdateGame });
                        break;
                    case MetadataPlugin metadataPlugin:
                        MetadataSources.Add(new AddonMetadataSource(metadataPlugin));
                        break;
                }
            }

            session.Importer.AddLibraries(Libraries);
            ReportProblems();
        }

        /// <summary>A notification for add-ons that couldn't be loaded (Settings › Add-ons says why).</summary>
        private void ReportProblems()
        {
            var broken = Installed.Where(a => a.State is AddonState.Failed or AddonState.Unsupported).ToList();
            if (broken.Count == 0)
            {
                Library.Notifications.Remove("addons");
                return;
            }

            var names = string.Join(", ", broken.Select(a => a.Name));
            Library.Notifications.Add("addons",
                broken.Count == 1 ? $"The add-on {names} couldn't be loaded. Settings › Add-ons says why." : $"{broken.Count} add-ons couldn't be loaded ({names}). Settings › Add-ons says why.",
                NotificationType.Error, () => Ui?.OpenPluginSettings(Guid.Empty));
        }

        public GameViewModel FindGame(Guid id) => Library.Games.FirstOrDefault(a => a.Id == id) ?? Library.AllGames.FirstOrDefault(a => a.Id == id);

        private void UpdateGame(Guid id, Action<Game> change) => OnUi(() =>
        {
            var game = Database.Games[id];
            if (game != null)
            {
                change(game);
                Database.Games.Update(game);
            }
        });

        public static T OnUi<T>(Func<T> func) =>
            Dispatcher.UIThread.CheckAccess() ? func() : Dispatcher.UIThread.Invoke(func);

        public static void OnUi(Action action)
        {
            if (Dispatcher.UIThread.CheckAccess())
            {
                action();
            }
            else
            {
                Dispatcher.UIThread.Invoke(action);
            }
        }

        /// <summary>Runs something on every loaded plugin; one that throws is logged and the others still run.</summary>
        private void Each(string what, Action<Plugin> action)
        {
            foreach (var plugin in AllPlugins.ToList())
            {
                try
                {
                    action(plugin);
                }
                catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
                {
                    Log.Error(e, $"Add-on plugin {plugin.GetType().Name} failed in {what}.");
                }
            }
        }

        public void ApplicationStarted() => Each(nameof(Plugin.OnApplicationStarted), p => p.OnApplicationStarted(new OnApplicationStartedEventArgs()));

        public void ApplicationStopped() => Each(nameof(Plugin.OnApplicationStopped), p => p.OnApplicationStopped(new OnApplicationStoppedEventArgs()));

        public void LibraryUpdated() => Each(nameof(Plugin.OnLibraryUpdated), p => p.OnLibraryUpdated(new OnLibraryUpdatedEventArgs()));

        public void GameSelected(List<Game> oldGames, List<Game> newGames) =>
            Each(nameof(Plugin.OnGameSelected), p => p.OnGameSelected(new OnGameSelectedEventArgs(oldGames, newGames)));

        /// <summary>OnGameStarting for each plugin; false when one called the start off.</summary>
        public bool GameStarting(Game game, GameAction action)
        {
            var args = new OnGameStartingEventArgs { Game = game, SourceAction = action };
            Each(nameof(Plugin.OnGameStarting), p => p.OnGameStarting(args));
            if (args.CancelStartup)
            {
                Each(nameof(Plugin.OnGameStartupCancelled), p => p.OnGameStartupCancelled(new OnGameStartupCancelledEventArgs { Game = game }));
            }

            return !args.CancelStartup;
        }

        public void GameStarted(Game game) => Each(nameof(Plugin.OnGameStarted), p => p.OnGameStarted(new OnGameStartedEventArgs { Game = game }));

        public void GameStopped(Game game, ulong seconds) =>
            Each(nameof(Plugin.OnGameStopped), p => p.OnGameStopped(new OnGameStoppedEventArgs { Game = game, ElapsedSeconds = seconds }));

        public void GameInstalled(Game game) => Each(nameof(Plugin.OnGameInstalled), p => p.OnGameInstalled(new OnGameInstalledEventArgs { Game = game }));

        public void GameUninstalled(Game game) => Each(nameof(Plugin.OnGameUninstalled), p => p.OnGameUninstalled(new OnGameUninstalledEventArgs { Game = game }));

        /// <summary>Ways to start a game that has no play action: its add-on library's, then any add-on's.</summary>
        public List<PlayController> PlayActions(Game game)
        {
            var result = new List<PlayController>();
            var own = Libraries.FirstOrDefault(a => a.Id == game.PluginId);
            if (own != null)
            {
                result.AddRange(own.PlayControllers(game));
            }

            foreach (var plugin in AllPlugins.Where(a => a is not LibraryPlugin || a.Id != game.PluginId))
            {
                try
                {
                    result.AddRange(AddonLibrary.Controllers(plugin, game));
                }
                catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
                {
                    Log.Error(e, $"Add-on plugin {plugin.GetType().Name} failed in GetPlayActions.");
                }
            }

            return result;
        }

        /// <summary>The add-ons' entries for a game's menu, in their order.</summary>
        public List<GameMenuItem> GameMenuItems(List<Game> games)
        {
            var items = new List<GameMenuItem>();
            Each(nameof(Plugin.GetGameMenuItems), p =>
            {
                var got = p.GetGameMenuItems(new GetGameMenuItemsArgs { Games = games });
                if (got != null)
                {
                    items.AddRange(got.Where(a => a != null));
                }
            });
            return items;
        }

        /// <summary>The add-ons' entries for the main menu (its Extensions submenu, as upstream).</summary>
        public List<MainMenuItem> MainMenuItems()
        {
            var items = new List<MainMenuItem>();
            Each(nameof(Plugin.GetMainMenuItems), p =>
            {
                var got = p.GetMainMenuItems(new GetMainMenuItemsArgs());
                if (got != null)
                {
                    items.AddRange(got.Where(a => a != null));
                }
            });
            return items;
        }

        public void RunGameMenuItem(GameMenuItem item, List<Game> games) => Run(item.Description, () => item.Action?.Invoke(new GameMenuItemActionArgs { Games = games, SourceItem = item }));

        public void RunMainMenuItem(MainMenuItem item) => Run(item.Description, () => item.Action?.Invoke(new MainMenuItemActionArgs { SourceItem = item }));

        private void Run(string name, Action action)
        {
            try
            {
                action();
            }
            catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
            {
                Log.Error(e, $"Add-on menu item {name} failed.");
                Library.Notifications.Add("addon-menu", $"The add-on's \"{name}\" failed: {e.Message}", NotificationType.Error);
            }
        }

        private List<SidebarItem> sidebarItems;
        private List<TopPanelItem> topPanelItems;

        /// <summary>The add-ons' sidebar items (asked for once, as upstream).</summary>
        public List<SidebarItem> SidebarItems() => sidebarItems ??= Collect(nameof(Plugin.GetSidebarItems), p => p.GetSidebarItems());

        /// <summary>The add-ons' top panel buttons (asked for once).</summary>
        public List<TopPanelItem> TopPanelItems() => topPanelItems ??= Collect(nameof(Plugin.GetTopPanelItems), p => p.GetTopPanelItems());

        /// <summary>The add-ons' commands for the search window (asked for each time it opens).</summary>
        public List<SearchItem> SearchCommands() => Collect(nameof(Plugin.GetSearchGlobalCommands), p => p.GetSearchGlobalCommands());

        private List<T> Collect<T>(string what, Func<Plugin, IEnumerable<T>> get) where T : class
        {
            var items = new List<T>();
            Each(what, p =>
            {
                var got = get(p);
                if (got != null)
                {
                    items.AddRange(got.Where(a => a != null));
                }
            });
            return items;
        }

        /// <summary>Runs an add-on's action (a sidebar or top panel item, a search command); a failure is logged and shown.</summary>
        public void RunAction(string name, Action action) => Run(name, action);

        private ControllerService controllers;

        /// <summary>Passes controller buttons and connections to the add-ons (OnControllerButtonStateChanged in fullscreen mode, OnDesktop… on the desktop).</summary>
        public void WatchControllers(ControllerService service)
        {
            controllers = service;
            service.ButtonStateChanged += (id, input, state) =>
            {
                var args = new OnControllerButtonStateChangedArgs { Button = input, State = state, Controller = ControllerOf(id) };
                if (session.Mode == ApplicationMode.Fullscreen)
                {
                    Each(nameof(Plugin.OnControllerButtonStateChanged), p => p.OnControllerButtonStateChanged(args));
                }
                else
                {
                    Each(nameof(Plugin.OnDesktopControllerButtonStateChanged), p => p.OnDesktopControllerButtonStateChanged(args));
                }
            };
            service.ControllerConnected += (id, name) =>
                Each(nameof(Plugin.OnControllerConnected), p => p.OnControllerConnected(new OnControllerConnectedArgs { Controller = new GamepadController { InstanceId = id, Name = name, Enabled = true } }));
            service.ControllerDisconnected += (id, name) =>
                Each(nameof(Plugin.OnControllerDisconnected), p => p.OnControllerDisconnected(new OnControllerDisconnectedArgs { Controller = new GamepadController { InstanceId = id, Name = name, Enabled = true } }));
        }

        private GamepadController ControllerOf(int id)
        {
            var name = controllers?.Connected.FirstOrDefault(a => a.Id == id).Name;
            return new GamepadController { InstanceId = id, Name = name, Enabled = true };
        }

        public List<GamepadController> Controllers() =>
            controllers?.Connected.Select(a => new GamepadController { InstanceId = a.Id, Name = a.Name, Enabled = true }).ToList() ?? new List<GamepadController>();

        /// <summary>A plugin's settings and their view, for Settings › Add-ons; null when it has none (or they fail).</summary>
        public (ISettings settings, Avalonia.Controls.Control view)? SettingsOf(Plugin plugin)
        {
            try
            {
                var settings = plugin.GetSettings(false);
                if (settings == null)
                {
                    return null;
                }

                var view = plugin.GetSettingsView(false);
                return (settings, view);
            }
            catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
            {
                Log.Error(e, $"Add-on plugin {plugin.GetType().Name} failed to give its settings.");
                return null;
            }
        }

        public static string NameOf(Plugin plugin) => plugin switch
        {
            LibraryPlugin a => a.Name,
            MetadataPlugin a => a.Name,
            _ => null
        };

        public void Dispose()
        {
            Each(nameof(Plugin.Dispose), p => p.Dispose());
        }
    }
}
