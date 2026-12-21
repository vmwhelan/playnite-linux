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
using System;
using System.Collections.Generic;
using System.Linq;

namespace Playnite.UI
{
    public partial class App : Application, IAppShell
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
                session = PlayniteSession.Start(StartupOptions.Current, new AvaloniaSynchronizationContext());
                library = new LibraryViewModel(session.Library, session.Launcher, session.Importer, session.Installer)
                {
                    Metadata = MetadataSourcesFor(session).CreateUpdater(session.Database),
                    DownloadMetadataAfterUpdate = () => session.AppSettings.Linux.DownloadMetadataForNewGames,
                    AfterImport = result =>
                    {
                        if (session.AppSettings.GameSortingNameAutofill)
                        {
                            SortingNames.FillMissing(session.Database, session.AppSettings.GameSortingNameRemovedArticles, result.AddedGames);
                        }
                    }
                };
                clientShutdown = new ClientShutdown(() => session.AppSettings.ClientAutoShutdown, session.Importer.GetLibrary, () => session.Launcher.ActiveCount);
                controllers = new ControllerService();
                controllers.ButtonPressed += OnControllerButton;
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

                if (ShouldUpdateLibraryOnStartup(session.AppSettings))
                {
                    session.AppSettings.LastLibraryUpdateCheck = DateTime.Now;
                    library.UpdateLibraryCommand.Execute(null);
                }

                desktop.Exit += (_, _) =>
                {
                    controllers?.Dispose();
                    fullscreenModel?.Dispose();
                    session?.Dispose();
                };
            }

            base.OnFrameworkInitializationCompleted();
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

        private void OnControllerButton(ControllerInput input)
        {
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

        public SettingsViewModel CreateSettings() => new SettingsViewModel(session.AppSettings, session.Importer, session.Database)
        {
            Sources = MetadataSourcesFor(session)
        };

        private Playnite.UI.Services.MetadataSources metadataSources;

        private Playnite.UI.Services.MetadataSources MetadataSourcesFor(PlayniteSession s) =>
            metadataSources ??= new Playnite.UI.Services.MetadataSources(s.Database, () => s.AppSettings);

        private WindowState stateBeforeGame = WindowState.Normal;
        private bool minimizedForGame;

        /// <summary>Upstream's "after launch" options: minimize or close Playnite once a game runs.</summary>
        private void OnGameStarted()
        {
            var settings = session.AppSettings;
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
            if (currentWindow != null && currentWindow.WindowState == WindowState.Minimized)
            {
                currentWindow.WindowState = currentWindow is FullscreenWindow ? WindowState.FullScreen : stateBeforeGame;
                currentWindow.Activate();
            }
        }

        public void SwitchToDesktop()
        {
            session.SwitchMode(ApplicationMode.Desktop);
            ReplaceWindow(new DesktopWindow { DataContext = new DesktopViewModel(library, this, session.AppSettings) });
        }

        public void SwitchToFullscreen()
        {
            session.SwitchMode(ApplicationMode.Fullscreen);
            fullscreenModel?.Dispose();
            fullscreenModel = new FullscreenViewModel(library, this, session.AppSettings);
            ReplaceWindow(new FullscreenWindow { DataContext = fullscreenModel });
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
            window.Show();
            window.Activate();
            old?.Close();
        }

        public void Exit()
        {
            Dispatcher.UIThread.Post(() => lifetime.Shutdown());
        }
    }
}
