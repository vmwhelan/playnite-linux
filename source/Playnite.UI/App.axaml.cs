using Playnite.Libraries;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Playnite.Common;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.UI.Services;
using Playnite.UI.ViewModels;
using Playnite.UI.Views;
using Playnite.Linux;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Playnite.UI
{
    public partial class App : Application, IAppShell, Playnite.UI.Services.IAddonUi
    {
        private IClassicDesktopStyleApplicationLifetime lifetime;
        private PlayniteSession session;
        private LibraryViewModel library;
        private ControllerService controllers;
        private Window currentWindow;
        private FullscreenViewModel fullscreenModel;
        private ClientShutdown clientShutdown;

        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                lifetime = desktop;
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var action = TakeDataAction(PlayniteSession.PrepareEnvironment(StartupOptions.Current));
                if (action != null)
                {
                    RunDataAction(action, desktop);
                }
                else
                {
                    StartSession(desktop);
                }
            }

            base.OnFrameworkInitializationCompleted();
        }

        /// <summary>A backup or restore handed over by the copy that started this one, else a scheduled backup that's due.</summary>
        private static PendingDataAction TakeDataAction(PlayniteSettings settings)
        {
            var action = DataBackup.TakeAction();
            if (action == null && settings.ShouldDataBackupOnStartup() && !settings.DatabasePath.IsNullOrEmpty())
            {
                action = new PendingDataAction
                {
                    Backup = DataBackup.AutomaticOptions(settings, PlaynitePaths.ConfigRootPath, Playnite.Database.GameDatabase.GetFullDbPath(settings.DatabasePath)),
                    IsAutomatic = true
                };
                settings.LastAutoBackup = DateTime.Now;
                settings.SaveSettings();
            }

            return action;
        }

        private void RunDataAction(PendingDataAction action, IClassicDesktopStyleApplicationLifetime desktop)
        {
            var model = new DataActionViewModel(action);
            var window = new DataActionWindow { DataContext = model };
            lifetime.MainWindow = window;
            var started = false;
            void Continue()
            {
                if (started)
                {
                    return;
                }

                started = true;
                if (action.Fullscreen)
                {
                    StartupOptions.Current.Fullscreen = true;
                }

                StartSession(desktop);
                window.Close();
                if (!model.ResultMessage.IsNullOrEmpty())
                {
                    library.StatusMessage = model.ResultMessage;
                }
            }

            window.Continued += Continue;
            window.Show();
            Dispatcher.UIThread.Post(async () =>
            {
                if (await model.Run())
                {
                    Continue();
                }
            });
        }

        /// <summary>
        /// Back Up Data… / Restore Data Backup…: the library can only be copied while it's closed, so a new start
        /// does the job and carries on as Playnite, and this one exits (upstream restarts the same way).
        /// </summary>
        public void HandOffDataAction(PendingDataAction action)
        {
            action.Fullscreen = currentWindow is FullscreenWindow;
            DataBackup.SaveAction(action);
            var command = Playnite.Linux.DesktopShortcut.GetCommand();
            var start = new System.Diagnostics.ProcessStartInfo(command[0]) { UseShellExecute = false };
            foreach (var argument in command.Skip(1))
            {
                start.ArgumentList.Add(argument);
            }

            start.ArgumentList.Add("--data-action");
            if (!StartupOptions.Current.UserDataDir.IsNullOrEmpty())
            {
                start.ArgumentList.Add("--user-data-dir");
                start.ArgumentList.Add(StartupOptions.Current.UserDataDir);
            }

            System.Diagnostics.Process.Start(start);
            Exit();
        }

        public PlayniteSettings Settings => session?.AppSettings;

        public int RunningGames => session?.Launcher.ActiveCount ?? 0;

        private void StartSession(IClassicDesktopStyleApplicationLifetime desktop)
        {
            {
                session = PlayniteSession.Start(StartupOptions.Current, new AvaloniaSynchronizationContext());
                SettingsViewModel.SystemFontNames = () => Avalonia.Media.FontManager.Current.SystemFonts.Select(a => a.Name).ToList();
                WatchFont(session.AppSettings);
                Playnite.Linux.EsDe.SyncEnabled = () => session.AppSettings.Linux.SyncEsDe;
                library = new LibraryViewModel(session.Library, session.Launcher, session.Importer, session.Installer)
                {
                    DownloadMetadataAfterUpdate = () => session.AppSettings.Linux.DownloadMetadataForNewGames,
                    PinnedGroupsStore = () => session.AppSettings.Linux.PinnedGroups,
                    PinsChanged = () => session.AppSettings.SaveSettings(),
                    AfterImport = result =>
                    {
                        if (session.AppSettings.GameSortingNameAutofill)
                        {
                            SortingNames.FillMissing(session.Database, session.AppSettings.GameSortingNameRemovedArticles, result.AddedGames);
                        }

                        addons?.LibraryUpdated();
                    }
                };
                StartAddons();
                library.Metadata = MetadataSourcesFor(session).CreateUpdater(session.Database);
                WatchThemes(session.AppSettings);
                clientShutdown = new ClientShutdown(() => session.AppSettings.ClientAutoShutdown, session.Importer.GetLibrary, () => session.Launcher.ActiveCount);
                controllers = new ControllerService();
                controllers.ButtonPressed += OnControllerButton;
                addons?.WatchControllers(controllers);
                StartGamescopeFocus();
                session.Launcher.GameStarted += game => Dispatcher.UIThread.Post(() =>
                {
                    clientShutdown.GameStarted();
                    OnGameStarted();
                });
                session.Launcher.GameStopped += (game, seconds) => Dispatcher.UIThread.Post(() =>
                {
                    OnGameStopped();
                    _ = clientShutdown.GameStopped(game, seconds);
                });
                ConfigurePlatformHooks();
                SetUpTray();

                if (session.Mode == ApplicationMode.Fullscreen)
                {
                    SwitchToFullscreen();
                }
                else
                {
                    SwitchToDesktop();
                    if (session.AppSettings.StartMinimized)
                    {
                        currentWindow.WindowState = WindowState.Minimized;
                    }
                }

                if (Program.Instance != null)
                {
                    Program.Instance.RequestReceived += request => Dispatcher.UIThread.Post(() => OnOtherStart(request));
                }

                if (StartupOptions.Current.StartGameId is Guid startId)
                {
                    Dispatcher.UIThread.Post(() => StartGame(startId), DispatcherPriority.Background);
                }

                if (session.IsFirstRun)
                {
                    // Libraries and IGDB are chosen before the first import.
                    Dispatcher.UIThread.Post(() => _ = RunFirstTimeSetup(), DispatcherPriority.Background);
                }
                else if (ShouldUpdateLibraryOnStartup(session.AppSettings))
                {
                    session.AppSettings.LastLibraryUpdateCheck = DateTime.Now;
                    library.UpdateLibraryCommand.Execute(null);
                }

                Dispatcher.UIThread.Post(() => addons?.ApplicationStarted(), DispatcherPriority.Background);
                if (session.AppSettings.ShouldCheckProgramUpdateStartup() && AppInfo.Version != null)
                {
                    session.AppSettings.LastProgramUpdateCheck = DateTime.Now;
                    _ = CheckForUpdate();
                }

                desktop.Exit += (_, _) =>
                {
                    addons?.ApplicationStopped();
                    addons?.Dispose();
                    controllers?.Dispose();
                    gamescopeFocus?.Dispose();
                    fullscreenModel?.Dispose();
                    session?.Dispose();
                };

                // Quit Session in Moonlight, logging out or a closed terminal stop Playnite with a signal:
                // shut down normally so settings and the library are saved.
                foreach (var signal in new[] { System.Runtime.InteropServices.PosixSignal.SIGTERM, System.Runtime.InteropServices.PosixSignal.SIGHUP, System.Runtime.InteropServices.PosixSignal.SIGINT })
                {
                    stopSignals.Add(System.Runtime.InteropServices.PosixSignalRegistration.Create(signal, context =>
                    {
                        context.Cancel = true;
                        Exit();
                    }));
                }
            }
        }

        private Avalonia.Styling.IStyle desktopTheme;
        private string desktopThemeId;
        private Avalonia.Styling.IStyle fullscreenTheme;
        private (Window window, string id) fullscreenThemed;

        /// <summary>Settings › Appearance › Theme and the fullscreen theme, applied right away (Cancel puts the old ones back).</summary>
        private void WatchThemes(PlayniteSettings settings)
        {
            var watched = settings.Fullscreen;
            System.ComponentModel.PropertyChangedEventHandler onFullscreen = (_, e) =>
            {
                if (e.PropertyName == nameof(FullscreenSettings.Theme))
                {
                    ApplyThemes();
                }
            };
            watched.PropertyChanged += onFullscreen;
            settings.PropertyChanged += (_, e) =>
            {
                // Cancel replaces the fullscreen settings object.
                if (!ReferenceEquals(watched, settings.Fullscreen))
                {
                    watched.PropertyChanged -= onFullscreen;
                    watched = settings.Fullscreen;
                    watched.PropertyChanged += onFullscreen;
                }

                if (e.PropertyName is null or "" or nameof(PlayniteSettings.Theme) or nameof(PlayniteSettings.Fullscreen))
                {
                    ApplyThemes();
                }
            };
            ApplyThemes();
        }

        /// <summary>
        /// The desktop theme goes on the application (every desktop window and dialog), the fullscreen theme on the
        /// fullscreen window only. A theme that fails to load leaves the default look and a notification saying why.
        /// </summary>
        public void ApplyThemes()
        {
            var settings = session?.AppSettings;
            if (settings == null)
            {
                return;
            }

            if (settings.Theme != desktopThemeId)
            {
                desktopThemeId = settings.Theme;
                if (desktopTheme != null)
                {
                    Styles.Remove(desktopTheme);
                }

                desktopTheme = Services.Themes.Resolve(ApplicationMode.Desktop, settings.Theme, out var error);
                if (desktopTheme != null)
                {
                    Styles.Add(desktopTheme);
                }

                ReportTheme("theme-desktop", error);
            }

            var window = currentWindow as FullscreenWindow;
            var id = settings.Fullscreen?.Theme;
            if (window != null && (fullscreenThemed.window != window || fullscreenThemed.id != id))
            {
                if (fullscreenTheme != null && fullscreenThemed.window == window)
                {
                    window.Styles.Remove(fullscreenTheme);
                }

                // Loaded again for each window: a style belongs to one window.
                fullscreenTheme = Services.Themes.Resolve(ApplicationMode.Fullscreen, id, out var error);
                if (fullscreenTheme != null)
                {
                    window.Styles.Add(fullscreenTheme);
                }

                fullscreenThemed = (window, id);
                ReportTheme("theme-fullscreen", error);
            }
        }

        private void ReportTheme(string id, string error)
        {
            if (error == null)
            {
                library?.Notifications.Remove(id);
            }
            else
            {
                library?.Notifications.Add(id, error, NotificationType.Error);
            }
        }

        private Avalonia.Styling.Style fontStyle;
        private string appliedFont;

        /// <summary>Settings › Appearance › Font, applied right away (Cancel puts the old one back).</summary>
        private void WatchFont(PlayniteSettings settings)
        {
            void Update() => ApplyFont(settings.Linux.FontFamily);
            System.ComponentModel.PropertyChangedEventHandler onLinux = (_, e) =>
            {
                if (e.PropertyName == nameof(Playnite.Linux.LinuxSettings.FontFamily))
                {
                    Update();
                }
            };
            var watched = settings.Linux;
            watched.PropertyChanged += onLinux;
            settings.PropertyChanged += (_, _) =>
            {
                // Cancel replaces the Linux settings object.
                if (!ReferenceEquals(watched, settings.Linux))
                {
                    watched.PropertyChanged -= onLinux;
                    watched = settings.Linux;
                    watched.PropertyChanged += onLinux;
                }

                Update();
            };
            Update();
        }

        /// <summary>Sets every window's and popup's font; null or a font that isn't installed keeps Inter.</summary>
        public void ApplyFont(string family)
        {
            if (family == appliedFont)
            {
                return;
            }

            appliedFont = family;
            if (fontStyle != null)
            {
                Styles.Remove(fontStyle);
                fontStyle = null;
            }

            if (string.IsNullOrWhiteSpace(family)
                || !Avalonia.Media.FontManager.Current.SystemFonts.Any(a => string.Equals(a.Name, family, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            fontStyle = new Avalonia.Styling.Style(x => Avalonia.Styling.Selectors.Is<TopLevel>(x))
            {
                Setters = { new Avalonia.Styling.Setter(Avalonia.Controls.Primitives.TemplatedControl.FontFamilyProperty, new Avalonia.Media.FontFamily(family)) }
            };
            Styles.Add(fontStyle);
        }

        /// <summary>
        /// The first-time setup over the main window; Finish imports the chosen libraries. Closing it early keeps
        /// the defaults and doesn't import (it's in the Playnite menu to run again).
        /// </summary>
        public async System.Threading.Tasks.Task RunFirstTimeSetup()
        {
            var model = new FirstRunViewModel(session.AppSettings, session.Importer.Libraries, () => MetadataSourcesFor(session).Igdb);
            var finished = currentWindow != null
                ? await new FirstRunWindow { DataContext = model }.ShowDialog<bool?>(currentWindow)
                : null;
            session.IsFirstRun = false;
            if (!session.AppSettings.FirstTimeWizardComplete)
            {
                session.AppSettings.FirstTimeWizardComplete = true;
                session.AppSettings.SaveSettings();
            }

            if (finished == true)
            {
                session.AppSettings.LastLibraryUpdateCheck = DateTime.Now;
                library.UpdateLibraryCommand.Execute(null);
            }
        }

        /// <summary>A later start of Playnite: show the window, or play the game it was asked to.</summary>
        internal void OnOtherStart(string request)
        {
            if (request.StartsWith("start ", StringComparison.Ordinal) && Guid.TryParse(request.Substring(6), out var id))
            {
                StartGame(id);
                return;
            }

            if (request == "gamescope" && !Playnite.Linux.Gamescope.IsInside)
            {
                // A gamescope session is starting: its Playnite takes over (it waits for this one to close).
                Exit();
                return;
            }

            if ((request == "fullscreen" || request == "gamescope") && session.Mode != ApplicationMode.Fullscreen)
            {
                SwitchToFullscreen();
            }
            else if (request == "desktop" && session.Mode != ApplicationMode.Desktop)
            {
                SwitchToDesktop();
            }

            if (currentWindow != null)
            {
                if (currentWindow.WindowState == WindowState.Minimized)
                {
                    currentWindow.WindowState = RestoredState(currentWindow);
                }

                currentWindow.Show();
                currentWindow.Activate();
            }
        }

        /// <summary>Plays a game by id (desktop shortcuts), as upstream's "--start".</summary>
        private void StartGame(Guid id)
        {
            var game = library?.AllGames.FirstOrDefault(a => a.Id == id);
            if (game == null)
            {
                Playnite.SDK.LogManager.GetLogger().Warn($"--start: no game with id {id}.");
                return;
            }

            library.Reveal(game);
            if (library.PlayCommand.CanExecute(null))
            {
                library.PlayCommand.Execute(null);
            }
        }

        public const string UpdateNotificationId = "PlayniteLinuxUpdate";

        /// <summary>The startup check: a release newer than this build shows up under the bell, linking to its page.</summary>
        private async System.Threading.Tasks.Task CheckForUpdate()
        {
            try
            {
                var release = await UpdateChecker.CheckAsync();
                if (release?.IsNewer == true)
                {
                    library?.Notifications.Add(UpdateNotificationId,
                        $"Playnite for Linux {release.Version} is out (you have {AppInfo.Version}). Click to open the download page.",
                        NotificationType.Info, () => ProcessStarter.StartUrl(release.Url));
                }
            }
            catch (Exception e)
            {
                // Offline, or GitHub didn't answer: try again next time.
                Playnite.SDK.LogManager.GetLogger().Warn($"Update check failed: {e.Message}");
            }
        }

        private static bool ShouldUpdateLibraryOnStartup(PlayniteSettings settings)
        {
            var since = DateTime.Now - settings.LastLibraryUpdateCheck;
            return settings.CheckForLibraryUpdates switch
            {
                LibraryUpdateCheckFrequency.OnEveryStartup => true,
                LibraryUpdateCheckFrequency.OnceADay => since.TotalDays >= 1,
                LibraryUpdateCheckFrequency.OnceAWeek => since.TotalDays >= 7,
                _ => false
            };
        }

        /// <summary>Gives core code access to screens and the pointer through Avalonia.</summary>
        private void ConfigurePlatformHooks()
        {
            Computer.ScreenProvider = () =>
            {
                var screens = currentWindow?.Screens;
                if (screens == null)
                {
                    return new List<ComputerScreen>();
                }

                return screens.All.Select(s => new ComputerScreen
                {
                    Primary = s.IsPrimary,
                    DeviceName = s.DisplayName,
                    Bounds = new System.Drawing.Rectangle(s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height),
                    WorkingArea = new System.Drawing.Rectangle(s.WorkingArea.X, s.WorkingArea.Y, s.WorkingArea.Width, s.WorkingArea.Height),
                    Dpi = s.Scaling
                }).ToList();
            };
        }

        private Playnite.Linux.GamescopeFocus gamescopeFocus;

        /// <summary>
        /// In a gamescope session: Playnite decides what gamescope shows. Games come to the front while they start
        /// and run, Playnite when none is; the Guide button switches between a running game and Playnite.
        /// </summary>
        private void StartGamescopeFocus()
        {
            if (!Playnite.Linux.Gamescope.IsInside)
            {
                return;
            }

            gamescopeFocus = Playnite.Linux.GamescopeFocus.Start();
            if (gamescopeFocus == null)
            {
                return;
            }

            session.Launcher.Launching += _ => gamescopeFocus.GameInFront = true;
            session.Launcher.StartFailed += (_, _) => Dispatcher.UIThread.Post(() => gamescopeFocus.GameInFront = session.Launcher.ActiveCount > 0);
        }

        /// <summary>The Guide button in a gamescope session while a game runs: Playnite or the game in front.</summary>
        private bool ToggleGamescopeFront()
        {
            if (gamescopeFocus == null || session.Launcher.ActiveCount == 0)
            {
                return false;
            }

            gamescopeFocus.GameInFront = !gamescopeFocus.GameInFront;
            if (!gamescopeFocus.GameInFront && currentWindow != null)
            {
                minimizedForGame = false;
                if (currentWindow.WindowState == WindowState.Minimized)
                {
                    currentWindow.WindowState = RestoredState(currentWindow);
                }

                currentWindow.Show();
                currentWindow.Activate();
            }

            return true;
        }

        private void OnControllerButton(ControllerInput input)
        {
            if (input == ControllerInput.Guide && ToggleGamescopeFront())
            {
                return;
            }

            if (currentWindow is FullscreenWindow && currentWindow.IsActive)
            {
                fullscreenModel?.HandleInput(input);
            }
            else if (input == ControllerInput.Guide && session.AppSettings.GuideControllerButtonSwitchesFullscreen)
            {
                // Like upstream: the guide button brings up fullscreen mode.
                SwitchToFullscreen();
            }
        }

        public SettingsViewModel CreateSettings() => new SettingsViewModel(session.AppSettings, session.Importer, session.Database, addons: addons)
        {
            Sources = MetadataSourcesFor(session)
        };

        private Playnite.UI.Services.MetadataSources metadataSources;

        private Playnite.UI.Services.MetadataSources MetadataSourcesFor(PlayniteSession s) =>
            metadataSources ??= new Playnite.UI.Services.MetadataSources(s.Database, () => s.AppSettings, extra: addons?.MetadataSources);

        private WindowState stateBeforeGame = WindowState.Normal;
        private readonly List<System.Runtime.InteropServices.PosixSignalRegistration> stopSignals = new();

        private Playnite.UI.Services.AddonHost addons;

        /// <summary>The state a minimized window comes back to: fullscreen, or the desktop window as it was left.</summary>
        private WindowState RestoredState(Window window) =>
            window is FullscreenWindow ? WindowState.FullScreen
            : session?.AppSettings.Linux.DesktopWindowMaximized == true ? WindowState.Maximized : WindowState.Normal;

        /// <summary>Loads the add-ons (before the first library update, so theirs are part of it) and passes them Playnite's events.</summary>
        private void StartAddons()
        {
            addons = new Playnite.UI.Services.AddonHost(session, library) { Ui = this };
            try
            {
                addons.Load();
            }
            catch (Exception e)
            {
                Playnite.SDK.LogManager.GetLogger().Error(e, "Failed to load add-ons.");
            }

            session.Launcher.AddonPlayActions = addons.PlayActions;
            session.Launcher.Starting = addons.GameStarting;
            session.Launcher.GameStarted += game => Dispatcher.UIThread.Post(() => addons.GameStarted(game));
            session.Launcher.GameStopped += (game, seconds) => Dispatcher.UIThread.Post(() => addons.GameStopped(game, seconds));
            session.Installer.Finished += (game, installed) => Dispatcher.UIThread.Post(() =>
            {
                if (installed)
                {
                    addons.GameInstalled(game);
                }
                else
                {
                    addons.GameUninstalled(game);
                }
            });
            var selected = new List<Playnite.SDK.Models.Game>();
            library.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(LibraryViewModel.SelectedGames))
                {
                    var now = library.SelectedGames.Select(a => a.Game).ToList();
                    if (!now.SequenceEqual(selected))
                    {
                        var old = selected;
                        selected = now;
                        addons.GameSelected(old, now);
                    }
                }
            };
        }

        Window Playnite.UI.Services.IAddonUi.CurrentWindow => currentWindow;

        DesktopViewModel Playnite.UI.Services.IAddonUi.Desktop => (currentWindow as DesktopWindow)?.DataContext as DesktopViewModel;

        bool Playnite.UI.Services.IAddonUi.OpenPluginSettings(Guid pluginId)
        {
            if (currentWindow is not DesktopWindow window)
            {
                return false;
            }

            var plugin = addons.AllPlugins.FirstOrDefault(a => a.Id == pluginId);
            window.OpenSettingsPage(plugin == null ? "Add-ons" : Playnite.UI.Services.AddonHost.NameOf(plugin) ?? addons.Installed.First(a => a.Plugins.Contains(plugin)).Name);
            return true;
        }

        void Playnite.UI.Services.IAddonUi.OpenSearch(string text) => (currentWindow as DesktopWindow)?.OpenSearch(text);

        bool? Playnite.UI.Services.IAddonUi.EditGames(List<Guid> ids) => currentWindow is DesktopWindow window
            ? Playnite.UI.Services.AddonDialogs.Wait(() => window.EditGames(ids))
            : null;

        void Playnite.UI.Services.IAddonUi.ToggleFullscreen()
        {
            if (session.Mode == ApplicationMode.Fullscreen)
            {
                SwitchToDesktop();
            }
            else
            {
                SwitchToFullscreen();
            }
        }

        void Playnite.UI.Services.IAddonUi.StartGame(Guid id, Playnite.SDK.Models.GameAction action)
        {
            var game = session.Database.Games[id];
            if (game != null)
            {
                Dispatcher.UIThread.Post(() => session.Launcher.Play(game, action));
            }
        }

        void Playnite.UI.Services.IAddonUi.InstallGame(Guid id)
        {
            var game = session.Database.Games[id];
            if (game != null)
            {
                Dispatcher.UIThread.Post(() => session.Installer.Install(game));
            }
        }

        void Playnite.UI.Services.IAddonUi.UninstallGame(Guid id)
        {
            var game = session.Database.Games[id];
            if (game != null)
            {
                Dispatcher.UIThread.Post(() => session.Installer.Uninstall(game));
            }
        }

        private bool minimizedForGame;

        /// <summary>Upstream's "after launch" options: minimize or close Playnite once a game runs.</summary>
        private void OnGameStarted()
        {
            var settings = session.AppSettings;
            if (gamescopeFocus != null)
            {
                // Gamescope shows the game; minimizing or closing would only leave nothing to come back to.
                gamescopeFocus.GameInFront = true;
                return;
            }

            if (currentWindow is FullscreenWindow)
            {
                if (settings.Fullscreen.MinimizeAfterGameStartup)
                {
                    MinimizeForGame();
                }
            }
            else if (settings.AfterLaunch == AfterLaunchOptions.Minimize)
            {
                MinimizeForGame();
            }
            else if (settings.AfterLaunch == AfterLaunchOptions.Close)
            {
                Exit();
            }
        }

        private void OnGameStopped()
        {
            if (session.Launcher.ActiveCount > 0)
            {
                return; // another game is still running
            }

            if (gamescopeFocus != null)
            {
                gamescopeFocus.GameInFront = false;
                currentWindow?.Activate();
                return;
            }

            var afterClose = session.AppSettings.AfterGameClose;
            if (currentWindow is not FullscreenWindow && afterClose == AfterGameCloseOptions.Exit)
            {
                Exit();
            }
            else if (minimizedForGame && (currentWindow is FullscreenWindow || afterClose != AfterGameCloseOptions.None))
            {
                RestoreAfterGame();
            }
        }

        private void MinimizeForGame()
        {
            if (currentWindow == null || currentWindow.WindowState == WindowState.Minimized)
            {
                return;
            }

            stateBeforeGame = currentWindow.WindowState;
            currentWindow.WindowState = WindowState.Minimized;
            minimizedForGame = true;
        }

        private void RestoreAfterGame()
        {
            minimizedForGame = false;
            if (currentWindow != null && (currentWindow.WindowState == WindowState.Minimized || !currentWindow.IsVisible))
            {
                currentWindow.WindowState = currentWindow is FullscreenWindow ? WindowState.FullScreen : stateBeforeGame;
                currentWindow.Show();
                currentWindow.Activate();
            }
        }

        public void SwitchToDesktop()
        {
            // A gamescope session started from the desktop: end it, and its launcher brings back desktop mode there.
            if (currentWindow != null && GamescopeSession.RequestDesktop())
            {
                Exit();
                return;
            }

            session.SwitchMode(ApplicationMode.Desktop);
            var window = new DesktopWindow { DataContext = new DesktopViewModel(library, this, session.AppSettings) { Addons = addons } };
            var linux = session.AppSettings.Linux;
            if (linux.DesktopWindowMaximized)
            {
                window.WindowState = WindowState.Maximized;
            }

            // Remembered for the next start: maximized or not (minimizing doesn't count).
            window.PropertyChanged += (_, e) =>
            {
                if (e.Property == Window.WindowStateProperty && window.WindowState is WindowState.Maximized or WindowState.Normal)
                {
                    linux.DesktopWindowMaximized = window.WindowState == WindowState.Maximized;
                }
            };
            ReplaceWindow(window);
        }

        public void SwitchToFullscreen()
        {
            session.SwitchMode(ApplicationMode.Fullscreen);
            fullscreenModel?.Dispose();
            fullscreenModel = new FullscreenViewModel(library, this, session.AppSettings);
            ReplaceWindow(new FullscreenWindow { DataContext = fullscreenModel });
            ApplyThemes();
        }

        private void ReplaceWindow(Window window)
        {
            minimizedForGame = false;
            var old = currentWindow;
            currentWindow = window;
            lifetime.MainWindow = window;
            window.Closed += (_, _) =>
            {
                // Closing the visible window (not a mode switch) exits the app.
                if (currentWindow == window)
                {
                    Exit();
                }
            };
            window.Closing += (_, e) =>
            {
                // Upstream's "close to tray" (desktop mode only), when there's a tray icon to come back from.
                if (!exiting && currentWindow == window && window is DesktopWindow && tray?.IsShown == true && session.AppSettings.CloseToTray)
                {
                    e.Cancel = true;
                    window.Hide();
                }
            };
            window.PropertyChanged += (_, e) =>
            {
                // Upstream's "minimize to tray".
                if (e.Property == Window.WindowStateProperty && window.WindowState == WindowState.Minimized && currentWindow == window
                    && window is DesktopWindow && tray?.IsShown == true && session.AppSettings.MinimizeToTray)
                {
                    Dispatcher.UIThread.Post(window.Hide);
                }
            };
            window.Show();
            // Close the old window first: closing it after activating can hand keyboard focus back to the desktop.
            old?.Close();
            window.Activate();
        }

        private bool exiting;
        private TrayService tray;

        public void Exit()
        {
            exiting = true;
            Dispatcher.UIThread.Post(() =>
            {
                tray?.Dispose();
                lifetime.Shutdown();
            });
        }

        /// <summary>The tray icon's click and "Open Playnite": bring the window back from the tray or the taskbar.</summary>
        public void ShowMainWindow()
        {
            if (currentWindow == null)
            {
                return;
            }

            if (currentWindow.WindowState == WindowState.Minimized)
            {
                currentWindow.WindowState = RestoredState(currentWindow);
            }

            currentWindow.Show();
            currentWindow.Activate();
        }

        private void SetUpTray()
        {
            tray = new TrayService(() => session.AppSettings, () => session.Database.Games,
                show: ShowMainWindow,
                fullscreen: () =>
                {
                    if (session.Mode != ApplicationMode.Fullscreen)
                    {
                        SwitchToFullscreen();
                    }

                    ShowMainWindow();
                },
                play: StartGame,
                exit: Exit)
            {
                Tools = () => session.Database.SoftwareApps,
                StartTool = id => library?.StartSoftwareTool(id)
            };
            tray.Update();

            // The menu follows the library (recent games, favorites) and the settings.
            var pending = false;
            void Rebuild()
            {
                if (pending)
                {
                    return;
                }

                pending = true;
                Dispatcher.UIThread.Post(() =>
                {
                    pending = false;
                    tray.Update();
                }, DispatcherPriority.Background);
            }

            session.Database.Games.ItemUpdated += (_, _) => Rebuild();
            session.Database.Games.ItemCollectionChanged += (_, _) => Rebuild();
            session.Database.SoftwareApps.ItemCollectionChanged += (_, _) => Rebuild();
            session.Database.SoftwareApps.ItemUpdated += (_, _) => Rebuild();
            session.AppSettings.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(PlayniteSettings.EnableTray) or nameof(PlayniteSettings.QuickLaunchItems) or nameof(PlayniteSettings.ShowHiddenInQuickLaunch))
                {
                    Rebuild();
                }
            };
        }
    }
}
