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
                library = new LibraryViewModel(session.Library, session.Launcher, session.Importer);
                controllers = new ControllerService();
                controllers.ButtonPressed += OnControllerButton;
                ConfigurePlatformHooks();

                if (session.Mode == ApplicationMode.Fullscreen)
                {
                    SwitchToFullscreen();
                }
                else
                {
                    SwitchToDesktop();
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

        public void SwitchToDesktop()
        {
            session.SwitchMode(ApplicationMode.Desktop);
            ReplaceWindow(new DesktopWindow { DataContext = new DesktopViewModel(library, this) });
        }

        public void SwitchToFullscreen()
        {
            session.SwitchMode(ApplicationMode.Fullscreen);
            fullscreenModel?.Dispose();
            fullscreenModel = new FullscreenViewModel(library, this);
            ReplaceWindow(new FullscreenWindow { DataContext = fullscreenModel });
        }

        private void ReplaceWindow(Window window)
        {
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
