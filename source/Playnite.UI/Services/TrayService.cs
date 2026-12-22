using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Playnite.Linux;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Playnite.UI.Services
{
    /// <summary>
    /// Upstream's tray icon (Settings › General): click to show Playnite; the menu has recently played and favorite
    /// games, Open Playnite, Open Fullscreen Mode and Exit. On Linux it's a StatusNotifierItem, which KDE, Xfce and
    /// most panels show (GNOME needs the AppIndicator extension).
    /// </summary>
    public sealed class TrayService : IDisposable
    {
        private readonly Func<PlayniteSettings> settings;
        private readonly Func<IEnumerable<Game>> games;
        private readonly Action show;
        private readonly Action fullscreen;
        private readonly Action<Guid> play;
        private readonly Action exit;
        private TrayIcon icon;

        /// <summary>Software tools for the menu's Tools submenu, and how to start one (upstream's tray has them).</summary>
        public Func<IEnumerable<AppSoftware>> Tools { get; set; }
        public Action<Guid> StartTool { get; set; }

        public TrayService(Func<PlayniteSettings> settings, Func<IEnumerable<Game>> games, Action show, Action fullscreen, Action<Guid> play, Action exit)
        {
            this.settings = settings;
            this.games = games;
            this.show = show;
            this.fullscreen = fullscreen;
            this.play = play;
            this.exit = exit;
        }

        private static bool? hostAvailable;

        /// <summary>Whether the desktop shows tray icons (a StatusNotifierWatcher is on the session bus).</summary>
        public static bool IsHostAvailable => hostAvailable ??= CheckHost();

        /// <summary>Set by tests: pretend the desktop has (or hasn't) a tray.</summary>
        public static void OverrideHostAvailable(bool? value) => hostAvailable = value;

        private static bool CheckHost()
        {
            try
            {
                var start = new ProcessStartInfo("dbus-send", "--session --print-reply --dest=org.freedesktop.DBus /org/freedesktop/DBus org.freedesktop.DBus.NameHasOwner string:org.kde.StatusNotifierWatcher")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false
                };
                using var process = Process.Start(start);
                var output = process.StandardOutput.ReadToEnd();
                process.WaitForExit(3000);
                return output.Contains("boolean true");
            }
            catch (Exception e)
            {
                Playnite.SDK.LogManager.GetLogger().Info($"Can't tell whether the desktop has a tray: {e.Message}");
                return false;
            }
        }

        /// <summary>True when the icon is showing, so hiding the window to the tray leaves a way back.</summary>
        public bool IsShown => icon != null && IsHostAvailable;

        /// <summary>The menu as built last (tests read it).</summary>
        public NativeMenu Menu => icon?.Menu;

        /// <summary>Shows or removes the icon per the settings, and rebuilds its menu.</summary>
        public void Update()
        {
            var wanted = settings().EnableTray && IsHostAvailable;
            if (!wanted)
            {
                Remove();
                return;
            }

            if (icon == null)
            {
                icon = new TrayIcon
                {
                    Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Playnite.UI/Assets/Images/applogo.png"))),
                    ToolTipText = "Playnite"
                };
                icon.Clicked += (_, _) => show();
                if (Application.Current != null)
                {
                    var icons = TrayIcon.GetIcons(Application.Current) ?? new TrayIcons();
                    icons.Add(icon);
                    TrayIcon.SetIcons(Application.Current, icons);
                }

                icon.IsVisible = true;
            }

            icon.Menu = BuildMenu();
        }

        private NativeMenu BuildMenu()
        {
            var s = settings();
            var all = games().ToList();
            var menu = new NativeMenu();
            NativeMenuItem Item(string header, Action action)
            {
                var item = new NativeMenuItem(header.Replace("_", "__"));
                item.Click += (_, _) => action();
                return item;
            }

            foreach (var game in QuickLaunch.Recent(all, s.QuickLaunchItems, s.ShowHiddenInQuickLaunch))
            {
                var id = game.Id;
                menu.Items.Add(Item(game.Name, () => play(id)));
            }

            var favorites = QuickLaunch.Favorites(all, s.ShowHiddenInQuickLaunch);
            if (favorites.Count > 0)
            {
                if (menu.Items.Count > 0)
                {
                    menu.Items.Add(new NativeMenuItemSeparator());
                }

                var submenu = new NativeMenu();
                foreach (var game in favorites)
                {
                    var id = game.Id;
                    submenu.Items.Add(Item(game.Name, () => play(id)));
                }

                menu.Items.Add(new NativeMenuItem("Favorites") { Menu = submenu });
            }

            if (menu.Items.Count > 0)
            {
                menu.Items.Add(new NativeMenuItemSeparator());
            }

            menu.Items.Add(Item("Open Playnite", show));
            menu.Items.Add(Item("Open Fullscreen Mode", fullscreen));
            var tools = Tools?.Invoke()?.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (tools?.Count > 0 && StartTool != null)
            {
                var submenu = new NativeMenu();
                foreach (var tool in tools)
                {
                    var id = tool.Id;
                    submenu.Items.Add(Item(tool.Name, () => StartTool(id)));
                }

                menu.Items.Add(new NativeMenuItem("Tools") { Menu = submenu });
            }
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(Item("Exit", exit));
            return menu;
        }

        private void Remove()
        {
            if (icon == null)
            {
                return;
            }

            icon.IsVisible = false;
            if (Application.Current != null)
            {
                TrayIcon.GetIcons(Application.Current)?.Remove(icon);
            }

            icon.Dispose();
            icon = null;
        }

        public void Dispose() => Remove();
    }
}
