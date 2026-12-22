using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Playnite.Linux.Addons;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.UI.Services;
using Playnite.UI.ViewModels;
using Playnite.UI.Views;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace Playnite.UI.Snapshots
{
    /// <summary>The window add-on dialogs open over, for the tests.</summary>
    internal sealed class TestAddonUi : IAddonUi
    {
        public Window CurrentWindow { get; set; }
        public DesktopViewModel Desktop => CurrentWindow?.DataContext as DesktopViewModel;
        public string OpenedSettings;
        public bool OpenPluginSettings(Guid pluginId)
        {
            OpenedSettings = pluginId.ToString();
            return true;
        }

        public void OpenSearch(string text) { }
        public bool? EditGames(List<Guid> ids) => null;
        public void ToggleFullscreen() { }
        public void StartGame(Guid id, GameAction action) { }
        public void InstallGame(Guid id) { }
        public void UninstallGame(Guid id) { }
    }

    internal static partial class Program
    {
        private static bool WaitUntil(Func<bool> condition, int ms = 5000)
        {
            var watch = Stopwatch.StartNew();
            while (!condition() && watch.ElapsedMilliseconds < ms)
            {
                Pump(50);
            }

            return condition();
        }

        /// <summary>
        /// The sample add-on (source/Samples/SampleAddon) from the add-ons folder: it loads, its library imports and
        /// plays and installs games, its metadata source fills fields, its menus, events and settings page work,
        /// and add-ons that can't run are listed with the reason.
        /// </summary>
        private static bool AddonsTest(PlayniteSession session, LibraryViewModel library, DesktopWindow desktop, string outDir)
        {
            var sample = Path.Combine(AppContext.BaseDirectory, "SampleAddon");
            var folder = PlaynitePaths.ExtensionsUserDataPath;
            void Install(string name, string manifest, bool withModule)
            {
                var dir = Path.Combine(folder, name);
                Directory.CreateDirectory(dir);
                if (withModule)
                {
                    foreach (var file in Directory.GetFiles(sample))
                    {
                        File.Copy(file, Path.Combine(dir, Path.GetFileName(file)), true);
                    }
                }

                if (manifest != null)
                {
                    File.WriteAllText(Path.Combine(dir, "extension.yaml"), manifest);
                }
            }

            var ok = Check(File.Exists(Path.Combine(sample, "SampleAddon.dll")), $"the sample add-on was built next to the tests ({sample})");
            Install("SampleAddon", null, true);
            Install("SampleOff", "Id: Sample_Off\nName: Turned Off\nVersion: 1.0\nModule: SampleAddon.dll\nType: GenericPlugin\n", true);
            Install("ScriptAddon", "Id: Sample_Script\nName: Script Add-on\nVersion: 1.0\nModule: script.psm1\nType: Script\n", false);
            Install("Missing", "Id: Sample_Missing\nName: Missing Module\nVersion: 1.0\nModule: Nope.dll\nType: GenericPlugin\n", false);
            session.AppSettings.DisabledPlugins = new List<string> { "Sample_Off" };

            var ui = new TestAddonUi { CurrentWindow = desktop };
            var host = new AddonHost(session, library) { Ui = ui };
            host.Load();
            AddonState StateOf(string id) => host.Installed.FirstOrDefault(a => a.Id == id)?.State ?? (AddonState)(-1);
            string ReasonOf(string id) => host.Installed.FirstOrDefault(a => a.Id == id)?.Reason;
            ok &= Check(StateOf("PlayniteLinux_SampleAddon") == AddonState.Loaded && host.AllPlugins.Count() == 3,
                $"the sample add-on loads with its three plugins ({StateOf("PlayniteLinux_SampleAddon")}: {ReasonOf("PlayniteLinux_SampleAddon")}; {string.Join(", ", host.AllPlugins.Select(a => a.GetType().Name))})");
            ok &= Check(StateOf("Sample_Off") == AddonState.Disabled, "an add-on turned off isn't loaded");
            ok &= Check(StateOf("Sample_Script") == AddonState.Unsupported && ReasonOf("Sample_Script")?.Contains("PowerShell") == true,
                $"a script add-on is listed as not runnable here ({ReasonOf("Sample_Script")})");
            ok &= Check(StateOf("Sample_Missing") == AddonState.Failed && ReasonOf("Sample_Missing")?.Contains("Nope.dll") == true,
                $"an add-on without its module failed, saying why ({ReasonOf("Sample_Missing")})");
            ok &= Check(library.Notifications.Messages.Any(a => a.Id == "addons"), "add-ons that couldn't load are reported in the notifications");

            var plugin = host.AllPlugins.First(a => a.GetType().Name == "SamplePlugin");
            List<string> Events() => (List<string>)plugin.GetType().GetProperty("Events").GetValue(plugin);

            // Events and the API.
            host.ApplicationStarted();
            ok &= Check(Events().Contains("started") && library.Notifications.Messages.Any(a => a.Id == "sample-started"),
                "OnApplicationStarted runs, and the add-on can add notifications");

            // Its library: imported with the others, games played and installed through its controllers.
            var addonLibrary = host.Libraries.FirstOrDefault();
            ok &= Check(addonLibrary != null && session.Importer.Libraries.Contains(addonLibrary), "the add-on's library joins Playnite's libraries");
            session.Importer.ImportLibrary(addonLibrary.Id);
            Pump(300);
            var quest = session.Database.Games.FirstOrDefault(a => a.Name == "Sample Quest");
            var racer = session.Database.Games.FirstOrDefault(a => a.Name == "Sample Racer");
            ok &= Check(quest?.IsInstalled == true && racer?.IsInstalled == false && quest.PluginId == addonLibrary.Id,
                "the add-on's games are imported (one installed, one not)");

            session.Launcher.AddonPlayActions = host.PlayActions;
            session.Launcher.Starting = host.GameStarting;
            Action<Game> started = game => host.GameStarted(game);
            Action<Game, ulong> stopped = (game, seconds) => host.GameStopped(game, seconds);
            session.Launcher.GameStarted += started;
            session.Launcher.GameStopped += stopped;
            var playtime = quest.Playtime;
            session.Launcher.Play(quest);
            var played = WaitUntil(() => Events().Contains("stopped Sample Quest"));
            ok &= Check(played && Events().Contains("starting Sample Quest") && Events().Contains("started Sample Quest")
                    && session.Database.Games[quest.Id].Playtime == playtime + 1 && !session.Database.Games[quest.Id].IsRunning,
                $"a game of the add-on's library plays through its play controller, with OnGameStarting/Started/Stopped ({string.Join("; ", Events())})");

            var blocked = new Game("Blocked by Sample") { IsInstalled = true, GameActions = new System.Collections.ObjectModel.ObservableCollection<GameAction> { new GameAction { Name = "Play", IsPlayAction = true, Type = GameActionType.File, Path = "/bin/true" } } };
            session.Database.Games.Add(blocked);
            session.Launcher.Play(blocked);
            Pump(300);
            ok &= Check(Events().Contains("starting Blocked by Sample") && !session.Launcher.IsRunning(blocked.Id) && session.Database.Games[blocked.Id].PlayCount == 0,
                "an add-on can call a start off from OnGameStarting");
            session.Database.Games.Remove(blocked.Id);

            session.Installer.PollInterval = TimeSpan.FromMilliseconds(100);
            session.Installer.Finished += (game, installed) =>
            {
                if (installed)
                {
                    host.GameInstalled(game);
                }
            };
            session.Installer.Install(racer);
            var installed = WaitUntil(() => session.Database.Games[racer.Id].IsInstalled && !session.Database.Games[racer.Id].IsInstalling);
            ok &= Check(installed && session.Database.Games[racer.Id].InstallDirectory == "/tmp/sample-install" && WaitUntil(() => Events().Contains("installed Sample Racer"), 1000),
                "a game of the add-on's library installs through its install controller (folder from the add-on, OnGameInstalled)");

            // Its metadata source.
            var source = host.MetadataSources.FirstOrDefault();
            var fetched = source?.Fetch(quest, CancellationToken.None);
            ok &= Check(source?.Name == "Sample Metadata" && fetched?.Description == "Sample description of Sample Quest." && fetched.Genres.SequenceEqual(new[] { "Sample Genre" }),
                "the add-on's metadata plugin is a metadata source");
            var sources = new Playnite.UI.Services.MetadataSources(session.Database, () => session.AppSettings, extra: host.MetadataSources);
            ok &= Check(sources.All.Contains(source), "it's listed with the built-in sources (Settings › Metadata)");

            // Menus.
            var menu = host.GameMenuItems(new List<Game> { quest });
            var tagItem = menu.FirstOrDefault(a => a.Description == "Tag Games");
            ok &= Check(tagItem?.MenuSection == "Sample", "the add-on's game menu entries are offered");
            host.RunGameMenuItem(tagItem, new List<Game> { quest });
            var tagged = session.Database.Games[quest.Id];
            ok &= Check(tagged.TagIds?.Any(id => session.Database.Tags[id]?.Name == "Tested") == true, "a game menu entry runs and changes the game through the database API");
            var built = AddonMenuBuilder.Build(menu, _ => { });
            ok &= Check(built.Count == 1 && built[0] is MenuItem { Header: "Sample" } submenu && submenu.Items.Count == 1, "entries are put in submenus by their section");
            var main = host.MainMenuItems();
            host.RunMainMenuItem(main.First());
            ok &= Check(library.Notifications.Messages.Any(a => a.Id == "sample-count"), "a main menu entry runs");

            // Selection reaches OnGameSelected.
            host.GameSelected(new List<Game>(), new List<Game> { quest });
            ok &= Check(Events().Contains("selected Sample Quest"), "OnGameSelected");

            // Dialogs, synchronous for the add-on: a background job under a progress window that closes itself.
            var progress = host.Dialogs.ActivateGlobalProgress(args =>
            {
                args.Text = "Working";
                Thread.Sleep(200);
            }, new GlobalProgressOptions("Sample work"));
            ok &= Check(progress.Result == true && progress.Error == null && !desktop.OwnedWindows.Any(), "global progress runs the add-on's work and closes when done");
            var failed = host.Dialogs.ActivateGlobalProgress(_ => throw new InvalidOperationException("boom"), new GlobalProgressOptions("Failing"));
            ok &= Check(failed.Result == false && failed.Error?.Message == "boom", "a failing job is reported to the add-on");

            // Sidebar, top panel and search, in a desktop window with the add-ons.
            {
                var model = new DesktopViewModel(library, new NullShell(), session.AppSettings) { Addons = host };
                var desk = new DesktopWindow { DataContext = model, Width = 1400, Height = 860 };
                ui.CurrentWindow = desk;
                desk.Show();
                Pump(500);
                var sideButtons = desk.GetVisualDescendants().OfType<ToggleButton>()
                    .Where(b => b.DataContext is AddonSidebarEntry && b.IsEffectivelyVisible).ToList();
                ok &= Check(sideButtons.Count == 2 && model.AddonSidebarItems.Count == 2, $"the add-on's sidebar items are in the sidebar ({sideButtons.Count})");
                var button = model.AddonSidebarItems.First(a => !a.IsView);
                button.ActivateCommand.Execute(null);
                ok &= Check(Events().Contains("sidebar button") && model.IsLibraryVisible, "a sidebar button runs its action, the library stays");
                var viewItem = model.AddonSidebarItems.First(a => a.IsView);
                viewItem.ActivateCommand.Execute(null);
                Pump(300);
                var shown = desk.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(a => a.Name == "SampleView");
                ok &= Check(Events().Contains("view opened") && model.IsAddonViewVisible && !model.IsLibraryVisible && shown?.IsEffectivelyVisible == true && viewItem.IsOpen,
                    "a sidebar view opens the add-on's view in place of the library");
                Snapshot(desk, Path.Combine(outDir, "desktop-addon-view.png"));
                model.ShowLibraryViewCommand.Execute(null);
                ok &= Check(Events().Contains("view closed") && model.IsLibraryVisible && !viewItem.IsOpen, "going back to the library closes it (Closed)");
                viewItem.ActivateCommand.Execute(null);
                model.ShowStatisticsViewCommand.Execute(null);
                ok &= Check(!model.IsAddonViewVisible && model.IsStatisticsVisible, "statistics replace an open add-on view");
                model.ShowLibraryViewCommand.Execute(null);

                var top = desk.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.DataContext is AddonTopPanelEntry && b.IsEffectivelyVisible);
                ok &= Check(top != null, "the add-on's top panel button is in the top panel");
                model.AddonTopPanelItems[0].ActivateCommand.Execute(null);
                ok &= Check(Events().Contains("top panel"), "and runs its action");

                var search = desk.CreateSearch();
                search.SearchTerm = "#Sample command";
                var command = search.Results.FirstOrDefault(a => a.Command?.Name == "Sample command");
                ok &= Check(command != null, "the add-on's search commands are in the search window");
                command?.Command.Run();
                ok &= Check(Events().Contains("search command"), "and run");
                search.SearchTerm = "sample quest";
                ok &= Check(WaitUntil(() => search.Results.Any(a => a.Title == "Sample Quest")) && search.Heading == "Sample search",
                    $"a keyword search (\"sample …\") searches in the add-on ({search.Heading}: {string.Join(", ", search.Results.Select(a => a.Title))})");
                desk.Close();
                ui.CurrentWindow = desktop;
            }

            // Settings › Add-ons and the add-on's own page.
            var settings = new SettingsViewModel(session.AppSettings, session.Importer, session.Database, addons: host);
            var addonsPage = settings.AllPages.FirstOrDefault(a => a.IsAddonsPage);
            var samplePage = settings.AllPages.FirstOrDefault(a => a.IsAddonPage);
            ok &= Check(addonsPage != null && settings.AddonRows.Count == 4 && samplePage?.Title == "Sample Add-on" && samplePage.Addon.View != null,
                $"Settings › Add-ons lists the add-ons, with a page for the one with settings ({settings.AddonRows.Count}, {samplePage?.Title})");
            var window = new SettingsWindow { DataContext = settings, Width = 1000, Height = 760 };
            settings.SelectedPage = addonsPage;
            Snapshot(window, Path.Combine(outDir, "settings-addons.png"));
            settings.SelectedPage = samplePage;
            Snapshot(window, Path.Combine(outDir, "settings-addon.png"));
            var box = window.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(a => a.Name == "SampleTagName");
            ok &= Check(box?.Text == "Tested" && box.IsEffectivelyVisible, "the add-on's settings view shows, bound to its settings");
            box.Text = " ";
            ok &= Check(settings.VerifyAddons().Any(a => a.Contains("can't be empty")), "the add-on's own checks run before saving");
            box.Text = "Played";
            ok &= Check(settings.VerifyAddons().Count == 0, "and pass once fixed");
            settings.Save();
            var file = Path.Combine(PlaynitePaths.ExtensionsDataPath, plugin.Id.ToString(), "config.json");
            ok &= Check(File.Exists(file) && File.ReadAllText(file).Contains("Played"), "saving settings saves the add-on's too (its config.json)");
            var off = settings.AddonRows.First(a => a.Info.Id == "PlayniteLinux_SampleAddon");
            off.IsEnabled = false;
            ok &= Check(session.AppSettings.DisabledPlugins.Contains("PlayniteLinux_SampleAddon") && off.RestartHint, "an add-on can be turned off (from the next start)");
            off.IsEnabled = true;
            window.Close();

            session.Launcher.GameStarted -= started;
            session.Launcher.GameStopped -= stopped;
            session.Launcher.AddonPlayActions = null;
            session.Launcher.Starting = null;
            session.AppSettings.DisabledPlugins = new List<string>();
            session.Importer.RemoveLibraries(host.Libraries.Select(a => a.Id));
            foreach (var game in session.Database.Games.Where(a => a.PluginId == addonLibrary.Id).ToList())
            {
                session.Database.Games.Remove(game.Id);
            }

            library.Notifications.Remove("addons");
            library.Notifications.Remove("sample-started");
            library.Notifications.Remove("sample-count");
            host.Dispose();
            Directory.Delete(folder, true);
            Pump(300);
            return ok;
        }
    }
}
