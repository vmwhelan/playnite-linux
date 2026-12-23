using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Playnite.Libraries;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using Playnite.UI;
using Playnite.UI.Services;
using Playnite.UI.ViewModels;
using Playnite.UI.Views;
using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite.UI.Snapshots
{
    internal class NullShell : IAppShell
    {
        public static PlayniteSession Session;
        public static int DesktopSwitches;
        public void SwitchToDesktop() => DesktopSwitches++;
        public void SwitchToFullscreen() { }
        public void Exit() { }
        public SettingsViewModel CreateSettings() => new SettingsViewModel(Session.AppSettings, Session.Importer, Session.Database,
            new[] { new Playnite.Linux.ProtonVersion("Proton 10.0", "/fake/Proton 10.0"), new Playnite.Linux.ProtonVersion("GE-Proton10-4", "/fake/GE-Proton10-4") });
    }

    /// <summary>A library whose games "launch" a native test process.</summary>
    internal class FakeLibrary : LocalLibraryPlugin
    {
        public static readonly Guid FakeId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        public override Guid Id => FakeId;
        public override string Name => "Fake";
        public override bool IsAvailable => true;
        public string NeverStartsDir { get; set; }

        protected override System.Collections.Generic.IEnumerable<GameMetadata> Scan(CancellationToken cancelToken)
        {
            yield return new GameMetadata { GameId = "sleeper", Name = "Library Launch Test", IsInstalled = true };
            yield return new GameMetadata { GameId = "never", Name = "Never Starts", IsInstalled = true, InstallDirectory = NeverStartsDir };
        }

        public override AutomaticPlayController GetPlayController(Game game) => game.GameId == "sleeper"
            ? new AutomaticPlayController(game) { Type = AutomaticPlayActionType.File, Path = "/bin/sleep", Arguments = "2", TrackingMode = TrackingMode.Process }
            // Nothing ever runs from this folder: stays "launching" until cancelled.
            : new AutomaticPlayController(game) { Type = AutomaticPlayActionType.File, Path = "/bin/true", TrackingMode = TrackingMode.Directory, TrackingPath = NeverStartsDir, TrackingFrequency = 200 };
    }

    /// <summary>A library with one game that "installs" when asked (like Steam finishing a download).</summary>
    internal class InstallableLibrary : LocalLibraryPlugin
    {
        public static readonly Guid InstallableId = Guid.Parse("22222222-3333-4444-5555-666666666666");
        public override Guid Id => InstallableId;
        public override string Name => "Shop";
        public override bool IsAvailable => true;
        public bool Installed { get; set; }
        public bool NeverFinishes { get; set; }
        public int InstallRequests { get; private set; }

        protected override System.Collections.Generic.IEnumerable<GameMetadata> Scan(CancellationToken cancelToken)
        {
            yield return new GameMetadata
            {
                GameId = "owned", Name = "Owned Not Installed", IsInstalled = Installed, Source = new MetadataNameProperty("Shop"),
                InstallDirectory = Installed ? "/opt/owned" : null,
                Platforms = new System.Collections.Generic.HashSet<MetadataProperty> { new MetadataSpecProperty("pc_linux") }
            };
        }

        public override AutomaticPlayController GetPlayController(Game game) =>
            new AutomaticPlayController(game) { Type = AutomaticPlayActionType.File, Path = "/bin/true", TrackingMode = TrackingMode.Process };

        public override bool CanInstall(Game game) => !game.IsInstalled;
        public override bool CanUninstall(Game game) => game.IsInstalled;
        public override bool CanShutdownClient => true;
        public int ShutdownRequests { get; private set; }
        public override void ShutdownClient() => ShutdownRequests++;

        public override void Install(Game game)
        {
            InstallRequests++;
            if (!NeverFinishes)
            {
                Task.Delay(2500).ContinueWith(_ => Installed = true);
            }
        }

        public override void Uninstall(Game game) => Task.Delay(600).ContinueWith(_ => Installed = false);

        public override bool? IsGameInstalled(Game game) => Installed;
    }

    internal static partial class Program
    {
        private static readonly string[] genres = { "Action", "Adventure", "Puzzle", "Platformer", "Strategy", "Racing" };
        private static readonly string[] studios = { "Lantern Works", "Bluefin Games", "Northlight Studio", "Pocket Comet" };
        private static readonly (string name, string platform, Color a, Color b, ulong hours)[] demoGames =
        {
            ("Nebula Drift", "PC (Linux)", Color.Parse("#2B5876"), Color.Parse("#4E4376"), 42),
            ("Hollow Lantern", "PC (Windows)", Color.Parse("#614385"), Color.Parse("#516395"), 12),
            ("Pixel Harbor", "Nintendo SNES", Color.Parse("#02AAB0"), Color.Parse("#00CDAC"), 3),
            ("Iron Meadow", "PC (Linux)", Color.Parse("#ED4264"), Color.Parse("#FFEDBC"), 0),
            ("Starfall Tactics", "PC (Windows)", Color.Parse("#1D2B64"), Color.Parse("#F8CDDA"), 77),
            ("Glacier Run", "Sony PlayStation 2", Color.Parse("#83A4D4"), Color.Parse("#B6FBFF"), 5),
            ("Rust & Bloom", "PC (Linux)", Color.Parse("#D38312"), Color.Parse("#A83279"), 18),
            ("Moonlit Arcade", "Sega Genesis", Color.Parse("#000428"), Color.Parse("#004E92"), 1),
            ("Verdant Echo", "PC (Windows)", Color.Parse("#11998E"), Color.Parse("#38EF7D"), 9),
            ("Cinder Keep", "PC (Linux)", Color.Parse("#CB356B"), Color.Parse("#BD3F32"), 0),
        };

        public static int Main(string[] args)
        {
            var realImport = args.Contains("--real-import");
            var selectIndex = Array.IndexOf(args, "--select");
            RealImportSelect = selectIndex >= 0 && selectIndex + 1 < args.Length ? args[selectIndex + 1] : null;
            args = args.Where((a, i) => a != "--real-import" && (selectIndex < 0 || (i != selectIndex && i != selectIndex + 1))).ToArray();
            var outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "snapshots");
            Directory.CreateDirectory(outDir);
            var dataDir = Path.Combine(outDir, "userdata");
            if (Directory.Exists(dataDir))
            {
                Directory.Delete(dataDir, true);
            }

            AppBuilder.Configure<App>()
                .UseSkia()
                .WithInterFont()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .SetupWithoutStarting();

            var session = PlayniteSession.Start(new StartupOptions { UserDataDir = dataDir }, SynchronizationContext.Current ?? new AvaloniaSynchronizationContext());
            // Never ask the real desktop about its tray.
            Playnite.UI.Services.TrayService.OverrideHostAvailable(false);
            // Never touch the real ~/.config/autostart.
            SettingsViewModel.AutostartPath = Path.Combine(dataDir, "autostart", "playnite.desktop");
            NullShell.Session = session;
            if (realImport)
            {
                return RealImport(session, outDir);
            }

            var ok0 = FirstRunTest(session, outDir);
            var emptyLibrary = new LibraryViewModel(session.Library, session.Launcher, session.Importer);
            Snapshot(new DesktopWindow { DataContext = new DesktopViewModel(emptyLibrary, new NullShell()), Width = 1400, Height = 860 }, Path.Combine(outDir, "desktop-empty.png"));

            SeedLibrary(session, Path.Combine(outDir, "covers"));
            Pump(300); // database events reach the library on the UI thread
            var library = new LibraryViewModel(session.Library, session.Launcher, session.Importer);
            Console.WriteLine($"Library: {library.Games.Count} games");

            var desktopModel = new DesktopViewModel(library, new NullShell());
            var desktop = new DesktopWindow { DataContext = desktopModel, Width = 1400, Height = 860 };
            library.SelectedGame = library.Games.First(a => a.Name == "Nebula Drift");
            Snapshot(desktop, Path.Combine(outDir, "desktop.png"));
            desktop.Width = 1000;
            desktop.Height = 760;
            Snapshot(desktop, Path.Combine(outDir, "desktop-narrow.png"));
            desktop.Width = 1400;
            desktop.Height = 860;
            desktopModel.ViewType = SDK.DesktopView.Grid;
            Snapshot(desktop, Path.Combine(outDir, "desktop-grid.png"));
            desktopModel.ViewType = SDK.DesktopView.List;
            desktopModel.IsFilterPanelVisible = true;
            library.Filters.Groups.First(a => a.Title == "Platform").Options.First(a => a.Name == "PC (Linux)").IsChecked = true;
            Snapshot(desktop, Path.Combine(outDir, "desktop-list-filtered.png"));
            var ok = Check(library.Games.Count > 0 && library.Games.All(a => a.Platforms.Contains("PC (Linux)")), $"platform filter shows only Linux games ({library.Games.Count})") && ok0;
            library.Filters.Clear();
            library.SetHidden(library.Games.First(a => a.Name == "Iron Meadow"), true);
            Pump(300);
            ok &= Check(library.Games.All(a => a.Name != "Iron Meadow"), "hidden game leaves the list");
            library.Filters.Hidden = true;
            ok &= Check(library.Games.Count == 1 && library.Games[0].Name == "Iron Meadow", "Hidden filter shows only hidden games");
            library.Filters.Clear();
            Pump(100);
            var ironPlatform = session.Database.Platforms[library.AllGames.First(a => a.Name == "Iron Meadow").Game.PlatformIds.First()].Name;
            var platformGroup = library.Filters.Groups.First(a => a.Title == "Platform");
            var visibleWithPlatform = library.Games.Count(g => g.Platforms.Contains(ironPlatform));
            ok &= Check((platformGroup.Options.FirstOrDefault(a => a.Name == ironPlatform)?.Count ?? 0) == visibleWithPlatform,
                $"platform counts leave hidden games out ({ironPlatform}: {platformGroup.Options.FirstOrDefault(a => a.Name == ironPlatform)?.Count} vs {visibleWithPlatform} shown)");

            var libraryGroup = library.Filters.Groups.First(a => a.Title == "Library");
            ok &= Check(libraryGroup.Options.Sum(a => a.Count) == library.Games.Count
                && library.Filters.Groups.Any(a => a.Title == "Source"),
                $"the Library filter has every game, added ones under Emulated or Added manually ({string.Join(", ", libraryGroup.Options.Select(a => $"{a.Name} {a.Count}"))}; {library.Games.Count} shown)");

            // "No games match" › Clear filters really clears them (its button was bound to a command that didn't exist).
            library.SearchText = "no game is called this";
            Pump(100);
            var clearButton = desktop.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Content as string == "Clear filters");
            ok &= Check(library.IsFilteredEmpty && clearButton?.Command != null && clearButton.Command.CanExecute(null), "the Clear filters button is wired up");
            clearButton?.Command?.Execute(null);
            Pump(100);
            ok &= Check(!library.IsFilteredEmpty && library.SearchText == string.Empty && library.Games.Count > 0, "Clear filters brings the games back");
            library.SetHidden(session.Library.Games.First(a => a.Name == "Iron Meadow"), false);
            Pump(300);
            desktopModel.IsFilterPanelVisible = false;
            desktopModel.ViewType = SDK.DesktopView.Details;
            ok &= ListColumnsTest(desktopModel, desktop, outDir);
            ok &= StatisticsTest(desktopModel, desktop, outDir);
            var dialog = new Window();
            dialog.Show();
            Pump(50);
            ok &= Check(desktop.Icon != null && dialog.Icon != null, $"windows (dialogs too) carry Playnite's icon for the taskbar ({desktop.Icon != null}, {dialog.Icon != null})");
            dialog.Close();
            ok &= FontTest(desktop, outDir);
            ok &= GroupingTest(session, desktopModel, desktop, outDir);
            ok &= PinnedGroupsTest(desktopModel, desktop, outDir);
            ok &= MultiSelectTest(session, desktopModel, desktop, outDir);
            ok &= FilterPresetsTest(session, desktopModel, desktop, outDir);
            ok &= LibraryManagerTest(session, outDir);
            ok &= DownloadMetadataWindowTest(session, library, outDir);
            ok &= BackupTest(session, outDir);
            ok &= SearchWindowTest(library, desktop, outDir);
            ok &= TrayTest(session);
            ok &= NotificationsTest(library, desktop, outDir);
            ok &= DownloadEmulatorsTest(outDir);
            ok &= ImageSearchTest(library, outDir);
            ok &= ToolsAndAboutTest(library, desktop, outDir);
            ok &= MiddleDragTest(desktopModel, desktop);
            ok &= AddonsTest(session, library, desktop, outDir);
            ok &= AddonBrowserTest(outDir);
            ok &= GamescopeTest(session, library, outDir);
            ok &= WebViewTest();

            var fullscreenModel = new FullscreenViewModel(library, new NullShell(), session.AppSettings);
            var fullscreen = new FullscreenWindow { DataContext = fullscreenModel, Width = 1600, Height = 900 };
            library.SelectedGame = library.Games.First(a => a.Name == "Hollow Lantern");
            Snapshot(fullscreen, Path.Combine(outDir, "fullscreen.png"));
            ok &= FullscreenTest(fullscreenModel, library, fullscreen, outDir);
            ok &= BackgroundFadeTest(library, fullscreen);
            ok &= FullscreenKeyboardTest(library, fullscreen);
            ok &= ThemesTest(desktop, fullscreen, outDir);
            fullscreen.Close();
            fullscreenModel.Dispose();

            var settingsModel = new NullShell().CreateSettings();
            var settingsWindow = new SettingsWindow { DataContext = settingsModel, Width = 1000, Height = 760 };
            Snapshot(settingsWindow, Path.Combine(outDir, "settings.png"));
            settingsModel.SelectedPage = settingsModel.AllPages.First(a => a.Title == "Grid View");
            Snapshot(settingsWindow, Path.Combine(outDir, "settings-grid.png"));
            settingsModel.SelectedPage = settingsModel.AllPages.First(a => a.Title == "Metadata");
            Snapshot(settingsWindow, Path.Combine(outDir, "settings-metadata.png"));
            settingsModel.SelectedPage = settingsModel.AllPages.First(a => a.Title == "Auto Close Clients");
            Snapshot(settingsWindow, Path.Combine(outDir, "settings-autoclose.png"));
            settingsModel.SelectedPage = settingsModel.Pages.First(a => a.Title == "Appearance");
            settingsModel.SelectedPage = settingsModel.AllPages.First(a => a.Title == "Advanced");
            Snapshot(settingsWindow, Path.Combine(outDir, "settings-advanced.png"));
            ok &= Check(settingsModel.StreamStartCommand.EndsWith(" --fullscreen") && settingsModel.StreamEndCommand.EndsWith(" --desktop")
                    && Playnite.UI.Program.RequestFor(StartupOptions.Parse(new[] { "--fullscreen" })) == "fullscreen"
                    && Playnite.UI.Program.RequestFor(StartupOptions.Parse(new[] { "--desktop" })) == "desktop"
                    && Playnite.UI.Program.RequestFor(StartupOptions.Parse(Array.Empty<string>())) == "show",
                "Moonlight/Sunshine: --fullscreen and --desktop switch a running Playnite; Settings › Advanced shows the commands");
            settingsModel.SelectedPage = settingsModel.Pages.First(a => a.Title == "Appearance");
            ok &= Check(settingsModel.SelectedPage?.Title == "General" && settingsModel.SelectedPage.Items.Any(a => a.Title == "Font"),
                "a parent settings page opens its first child (Appearance › General, with Font)");
            Snapshot(settingsWindow, Path.Combine(outDir, "settings-appearance-font.png"));
            settingsWindow.Close(); // closing without Save is a cancel

            library.SelectedGame = library.Games.First(a => a.Name == "Nebula Drift");
            var editor = new EditGameWindow { DataContext = library.CreateEditor(library.SelectedGame.Id) };
            Snapshot(editor, Path.Combine(outDir, "edit-game.png"));
            editor.Close();

            ok &= LaunchTest(session, library);
            ok &= LibraryLaunchAndCancelTest(session, Path.Combine(outDir, "never-starts"));
            ok &= EditTest(session, library, Path.Combine(outDir, "covers", "Nebula Drift.png"));
            ok &= MetadataPickTest(session, library, outDir);
            ok &= AddGamesTest(session, library, outDir);
            ok &= SettingsTest(session, Path.Combine(outDir, "never-starts"));
            ok &= SettingsPagesTest(session);
            ok &= ClientShutdownTest();
            ok &= InstallTest(session, outDir);
            ok &= EmulatorsTest(session, library, outDir);
            session.Dispose();
            Console.WriteLine(ok ? "ALL CHECKS PASSED" : "SOME CHECKS FAILED");
            return ok ? 0 : 1;
        }

        private static bool Check(bool condition, string what)
        {
            Console.WriteLine($"{(condition ? "ok  " : "FAIL")} {what}");
            return condition;
        }

        /// <summary>Plays a library game with no play action of its own, then cancels one that never starts.</summary>
        private static bool LibraryLaunchAndCancelTest(PlayniteSession session, string neverDir)
        {
            Directory.CreateDirectory(neverDir);
            var fake = new FakeLibrary { NeverStartsDir = neverDir };
            var importer = new LibraryImporter(session.Database, new LocalLibraryPlugin[] { fake }, () => SDK.PlaytimeImportMode.NewImportsOnly);
            var import = importer.ImportAll();
            var ok = Check(import.Added == 2, $"fake library import added {import.Added} games");
            Pump(200);
            var launcher = new GameLauncher(session.Database, importer);

            var sleeper = session.Database.Games.First(a => a.GameId == "sleeper");
            var stopped = false;
            launcher.GameStopped += (g, s) => stopped |= g.Id == sleeper.Id;
            launcher.StartFailed += (g, m) => Console.WriteLine($"Start failed: {g.Name}: {m}");
            launcher.Play(sleeper);
            var watch = Stopwatch.StartNew();
            while (!stopped && watch.Elapsed.TotalSeconds < 15)
            {
                Pump(100);
            }

            var played = session.Database.Games[sleeper.Id];
            ok &= Check(stopped && played.Playtime >= 1 && played.PlayCount == 1, $"library play controller tracked: playtime={played.Playtime}s count={played.PlayCount}");

            var never = session.Database.Games.First(a => a.GameId == "never");
            launcher.Play(never);
            Pump(800);
            ok &= Check(session.Database.Games[never.Id].IsLaunching, "never-starting game is launching");
            launcher.Cancel(never.Id);
            Pump(300);
            var cancelled = session.Database.Games[never.Id];
            ok &= Check(!cancelled.IsLaunching && !cancelled.IsRunning && cancelled.PlayCount == 0 && !launcher.IsRunning(never.Id), "cancel cleared launch state, no play recorded");
            return ok;
        }

        /// <summary>Install, uninstall and "stop waiting" through the library view, as the buttons do.</summary>
        private static bool InstallTest(PlayniteSession session, string outDir)
        {
            var shop = new InstallableLibrary();
            var importer = new LibraryImporter(session.Database, new LocalLibraryPlugin[] { shop }, () => SDK.PlaytimeImportMode.NewImportsOnly);
            importer.ImportAll();
            Pump(200);
            var installer = new GameInstaller(session.Database, importer) { PollInterval = TimeSpan.FromMilliseconds(150) };
            var launcher = new GameLauncher(session.Database, importer);
            var library = new LibraryViewModel(session.Library, launcher, importer, installer);
            bool? finished = null;
            installer.Finished += (g, installed) => finished = installed;

            library.SelectedGame = library.Games.First(a => a.Name == "Owned Not Installed");
            var ok = Check(library.SelectedGame.PrimaryActionText == "Install" && library.CanPlaySelected && !library.CanUninstallSelected,
                $"not-installed game offers Install ({library.SelectedGame.PrimaryActionText})");

            library.PlayCommand.Execute(null);
            Pump(200);
            ok &= Check(library.SelectedGame.IsInstalling && library.SelectedGame.PrimaryActionText == "Installing…" && !library.CanPlaySelected,
                "install handed to the launcher, game shows Installing");
            Snapshot(new DesktopWindow { DataContext = new DesktopViewModel(library, new NullShell()), Width = 1400, Height = 860 }, Path.Combine(outDir, "desktop-installing.png"));
            WaitFor(() => finished != null, 10);
            Pump(300);
            var game = session.Database.Games.First(a => a.GameId == "owned");
            ok &= Check(finished == true && game.IsInstalled && !game.IsInstalling && game.InstallDirectory == "/opt/owned",
                $"install noticed and library re-scanned (installed={game.IsInstalled}, dir={game.InstallDirectory})");
            ok &= Check(library.SelectedGame?.PrimaryActionText == "Play" && library.CanUninstallSelected, "installed game offers Play and Uninstall");

            finished = null;
            library.UninstallCommand.Execute(null);
            WaitFor(() => finished != null, 10);
            Pump(300);
            game = session.Database.Games[game.Id];
            ok &= Check(finished == false && !game.IsInstalled && !game.IsUninstalling, "uninstall noticed, game kept as not installed");

            shop.NeverFinishes = true;
            library.SelectedGame = library.Games.First(a => a.Id == game.Id);
            library.PlayCommand.Execute(null);
            Pump(400);
            ok &= Check(library.SelectedGame.CanStopTracking && library.SelectedGame.StopText == "Stop waiting", "stuck install offers Stop waiting");
            library.CancelLaunchCommand.Execute(null);
            Pump(400);
            game = session.Database.Games[game.Id];
            ok &= Check(!game.IsInstalling && !installer.IsWatching(game.Id) && shop.InstallRequests == 2, "stop waiting clears the install state");
            return ok;
        }

        private static void WaitFor(Func<bool> condition, int seconds)
        {
            var watch = Stopwatch.StartNew();
            while (!condition() && watch.Elapsed.TotalSeconds < seconds)
            {
                Pump(100);
            }
        }

        /// <summary>Group by, collapsing groups, and the explorer panel.</summary>
        private static bool StatisticsTest(DesktopViewModel model, DesktopWindow window, string outDir)
        {
            var ok = true;
            var library = model.Library;
            model.ShowStatisticsViewCommand.Execute(null);
            var stats = model.Statistics;
            var visible = library.AllGames.Count(a => !a.IsHidden);
            ok &= Check(model.IsStatisticsVisible && !model.IsLibraryVisible, "the sidebar switches to statistics");
            ok &= Check(stats.GlobalStats.TotalCount == (ulong)visible, $"statistics count the games that aren't hidden ({stats.GlobalStats.TotalCount})");
            ok &= Check(stats.GlobalStats.Installed.Value + stats.GlobalStats.NotInstalled.Value == stats.GlobalStats.TotalCount, "installed and uninstalled add up");
            var top = stats.GlobalStats.TopPlayed;
            ok &= Check(top.Count > 0 && top.Zip(top.Skip(1)).All(a => a.First.Value >= a.Second.Value), "most played is sorted by play time");

            stats.SelectedField = stats.FilterFields.Groups.First(a => a.Title == "Genre");
            stats.SelectedValue = stats.SelectedField.Options.First(a => a.Name == "Puzzle");
            var puzzle = library.AllGames.Count(a => !a.IsHidden && a.GenresText.Contains("Puzzle"));
            ok &= Check(stats.FilteredStats.TotalCount == (ulong)puzzle, $"filtered statistics count only Puzzle games ({stats.FilteredStats.TotalCount} of {puzzle})");
            Snapshot(window, Path.Combine(outDir, "desktop-statistics.png"));

            stats.IncludeHidden = true;
            ok &= Check(stats.GlobalStats.TotalCount == (ulong)library.AllGames.Count, "including hidden games counts them too");
            stats.IncludeHidden = false;

            var game = top[0].Game;
            model.ShowGame(game);
            ok &= Check(model.IsLibraryVisible && library.SelectedGame?.Id == game.Id, "a most-played game opens in the library");
            return ok;
        }

        private static bool ListColumnsTest(DesktopViewModel model, DesktopWindow window, string outDir)
        {
            var ok = true;
            var library = model.Library;
            var columns = model.ListColumns;
            model.ViewType = SDK.DesktopView.List;
            ok &= Check(string.Join(",", columns.Visible.Select(a => a.Header)) == "Icon,Name,Release Date,Genre,Last Played,Time Played,Library",
                "list view starts with upstream's default columns");

            // Long names stay inside their column.
            var name = columns.Visible.First(a => a.Header == "Name");
            columns.SetWidth(name, 150);
            columns.SetVisible(ListColumns.All.First(a => a.Header == "Developer"), true);
            ok &= Check(columns.Visible.Last().Header == "Developer" && columns.WidthOf(name) == 150, "columns can be added and resized");
            columns.SetWidth(name, 3);
            ok &= Check(columns.WidthOf(name) == ListColumns.MinWidth, "a column can't be made narrower than upstream's minimum");
            columns.SetWidth(name, 150);
            columns.Move(columns.Visible.Last(), 2);
            ok &= Check(columns.Visible[2].Header == "Developer", "a column can be moved");
            Snapshot(window, Path.Combine(outDir, "desktop-list.png"));
            var row = window.GetVisualDescendants().OfType<GameRow>().FirstOrDefault(a => a.IsEffectivelyVisible);
            ok &= Check(row != null && row.Children.OfType<TextBlock>().All(a => a.ClipToBounds && a.TextTrimming != TextTrimming.None),
                "cell text is trimmed and clipped to its column");

            // Header clicks sort, a second click reverses.
            library.Sort = LibrarySort.Developer;
            ok &= Check(!library.SortDescending && library.Games.First().FieldText(LibrarySort.Developer) != string.Empty,
                "sorting by a text column starts at A, games with a value first");
            library.Sort = LibrarySort.CriticScore;
            ok &= Check(library.SortDescending, "score columns start with the highest");
            library.Sort = LibrarySort.Name;

            columns.SetVisible(ListColumns.All.First(a => a.Header == "Developer"), false);
            columns.SetWidth(name, 300);
            foreach (var column in columns.Visible.ToList())
            {
                columns.SetVisible(column, false);
            }

            ok &= Check(columns.Visible.Count == 1, "the last column can't be hidden");
            foreach (var field in new[] { "Icon", "Name", "Release Date", "Genre", "Last Played", "Time Played", "Library" })
            {
                columns.SetVisible(ListColumns.All.First(a => a.Header == field), true);
            }

            model.ViewType = SDK.DesktopView.Details;
            return ok;
        }

        /// <summary>Ctrl-click selects several games; right-click keeps them; bulk edit changes only what's touched.</summary>
        private static bool MultiSelectTest(PlayniteSession session, DesktopViewModel model, DesktopWindow window, string outDir)
        {
            var library = model.Library;
            model.ViewType = SDK.DesktopView.Details;
            library.GroupBy = SDK.Models.GroupableField.None;
            library.SelectedGame = library.Games[0];
            Pump(500);

            Point RowCenter(GameViewModel game)
            {
                var item = window.GetVisualDescendants().OfType<ListBoxItem>().First(a => a.IsEffectivelyVisible && a.DataContext == game);
                return item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), window).Value;
            }

            void Click(GameViewModel game, Avalonia.Input.MouseButton button = Avalonia.Input.MouseButton.Left,
                Avalonia.Input.RawInputModifiers modifiers = Avalonia.Input.RawInputModifiers.None)
            {
                var at = RowCenter(game);
                window.MouseMove(at, modifiers);
                window.MouseDown(at, button, modifiers);
                window.MouseUp(at, button, modifiers);
                Pump(200);
            }

            var first = library.Games[0];
            var second = library.Games[1];
            var third = library.Games[2];
            Click(first);
            Click(second, modifiers: Avalonia.Input.RawInputModifiers.Control);
            var ok = Check(library.SelectedGames.Count == 2 && library.SelectedGames.Contains(first) && library.SelectedGames.Contains(second),
                $"Ctrl-click adds a game to the selection ({library.SelectedGames.Count} selected)");
            Click(third, modifiers: Avalonia.Input.RawInputModifiers.Shift);
            ok &= Check(library.SelectedGames.Count >= 2 && library.SelectedGames.Contains(third), "Shift-click extends it");
            Click(first);
            Click(second, modifiers: Avalonia.Input.RawInputModifiers.Control);
            Click(second, Avalonia.Input.MouseButton.Right);
            ok &= Check(library.SelectedGames.Count == 2, "right-clicking inside the selection keeps it (the menu acts on both)");
            ok &= Check(library.ActionGames(second).Count == 2 && library.ActionGames(third).Count == 1, "actions take the selection, or just the game clicked outside it");

            // Bulk edit: Action on one of the two, Puzzle added, Favorite for both.
            var db = session.Database;
            var actionId = db.Genres.Add("Action").Id;
            void SetGenres(GameViewModel g, params Guid[] ids)
            {
                var game = db.Games[g.Id];
                game.GenreIds = ids.ToList();
                db.Games.Update(game);
            }

            var racing = db.Genres.Add("Racing").Id;
            SetGenres(first, actionId, racing);
            SetGenres(second, racing);
            Pump(200);
            var bulk = new BulkEditViewModel(new[] { db.Games[first.Id], db.Games[second.Id] }, db);
            var actionItem = bulk.Genres.Items.Single(a => a.Name == "Action");
            ok &= Check(actionItem.IsChecked == null && bulk.Genres.Items.Single(a => a.Name == "Racing").IsChecked == true,
                "a genre only one game has is partly checked, a shared one checked");
            bulk.Genres.Add("Co-op");
            bulk.Favorite.IsChecked = true;
            var bulkWindow = new BulkEditWindow { DataContext = bulk, Width = 900, Height = 640 };
            Snapshot(bulkWindow, Path.Combine(outDir, "bulk-edit.png"));
            ok &= Check(bulk.Save(), "bulk edit saves");
            bulkWindow.Close();
            Pump(200);
            string Genres(GameViewModel g) => string.Join(",", db.Games[g.Id].GenreIds.Select(id => db.Genres[id].Name).OrderBy(a => a));
            ok &= Check(Genres(first) == "Action,Co-op,Racing" && Genres(second) == "Co-op,Racing",
                $"a new genre goes to both, the partly checked one stays as it was ({Genres(first)} | {Genres(second)})");
            ok &= Check(db.Games[first.Id].Favorite && db.Games[second.Id].Favorite && db.Games[first.Id].Name == first.Name,
                "Favorite set for both, untouched fields left alone");

            library.ChangeCategories(new[] { first, second }, new[] { db.Categories.Add("Shelf").Id }, Array.Empty<Guid>());
            ok &= Check(new[] { first, second }.All(g => db.Games[g.Id].CategoryIds.Contains(db.Categories.First(c => c.Name == "Shelf").Id)),
                "Set Category… for several games adds the category to each");
            library.SetFavorite(new[] { first, second }, false);
            Pump(200);
            library.SelectedGame = library.Games.First(a => a.Name == "Nebula Drift");
            Pump(200);
            return ok;
        }

        /// <summary>Save filters as a preset, leave it by changing a filter, pick it again, rename, delete.</summary>
        private static bool FilterPresetsTest(PlayniteSession session, DesktopViewModel model, DesktopWindow window, string outDir)
        {
            var library = model.Library;
            var presets = model.Presets;
            var db = session.Database;
            library.Filters.Clear();
            model.IsFilterPanelVisible = true;
            var genre = library.Filters.Groups.First(a => a.Title == "Genre");
            var puzzle = genre.Options.First(a => a.Name == "Puzzle");
            puzzle.IsChecked = true;
            library.Sort = LibrarySort.Playtime;
            library.GroupBy = SDK.Models.GroupableField.Platform;
            var count = library.Games.Count;
            var saved = presets.Save("Puzzles", withView: true, showInFullscreen: false);
            Pump(300);
            var ok = Check(saved != null && db.FilterPresets.Count(a => a.Name == "Puzzles") == 1 && presets.Active?.Id == saved.Id,
                "Save stores the preset in the library database and makes it active");
            var withSettings = new FilterPresets(db, library, session.AppSettings) { Active = saved };
            var remembered = session.AppSettings.SelectedFilterPreset == saved.Id;
            var afterRestart = new FilterPresets(db, library, session.AppSettings);
            ok &= Check(remembered && afterRestart.Active?.Id == saved.Id,
                "the active preset is remembered in the settings and comes back after a restart");
            withSettings.Active = null;
            afterRestart.Active = null;
            presets.Active = saved;
            Snapshot(window, Path.Combine(outDir, "filter-presets.png"));

            library.Filters.Favorites = true;
            ok &= Check(presets.Active == null, "changing a filter by hand leaves the preset");
            library.Filters.Clear();
            library.Sort = LibrarySort.Name;
            library.GroupBy = SDK.Models.GroupableField.None;
            presets.Active = presets.Presets.First(a => a.Name == "Puzzles");
            Pump(200);
            ok &= Check(genre.Options.First(a => a.Name == "Puzzle").IsChecked && library.Games.Count == count
                    && library.Sort == LibrarySort.Playtime && library.GroupBy == SDK.Models.GroupableField.Platform,
                $"picking it again brings back the filter, sort and grouping ({library.Games.Count} games)");

            ok &= Check(presets.Save("puzzles", withView: false, showInFullscreen: true)?.Id == saved.Id && db.FilterPresets.Count(a => a.Name.ToLower() == "puzzles") == 1,
                "saving under the same name replaces the preset");
            presets.Rename(presets.Active, "Brain Teasers", true);
            ok &= Check(db.FilterPresets[saved.Id].Name == "Brain Teasers" && presets.Presets.Any(a => a.Name == "Brain Teasers"), "Rename");
            presets.Remove(presets.Active);
            ok &= Check(db.FilterPresets[saved.Id] == null && presets.Active == null && !presets.Presets.Any(a => a.Id == saved.Id), "Delete");

            library.Filters.Clear();
            library.Sort = LibrarySort.Name;
            library.GroupBy = SDK.Models.GroupableField.None;
            model.IsFilterPanelVisible = false;
            Pump(200);
            return ok;
        }

        /// <summary>Library Manager: rename, merge (games follow), remove (taken off games), remove unused (emulators count).</summary>
        private static bool LibraryManagerTest(PlayniteSession session, string outDir)
        {
            var db = session.Database;
            var genres = db.Genres.Where(a => a.Name == "Racing" || a.Name == "Puzzle").ToList();
            var racing = db.Genres.First(a => a.Name == "Racing");
            var dupe = db.Genres.Add("Racing Game");
            var withDupe = db.Games.First(g => g.GenreIds?.Contains(racing.Id) != true);
            withDupe.GenreIds = (withDupe.GenreIds ?? new List<Guid>()).Append(dupe.Id).ToList();
            db.Games.Update(withDupe);
            var racingGames = db.Games.Count(g => g.GenreIds?.Contains(racing.Id) == true);

            var model = new LibraryManagerViewModel(db);
            var field = model.Fields.First(a => a.Title == "Genres");
            var window = new LibraryManagerWindow { DataContext = model, Width = 820, Height = 600 };
            Snapshot(window, Path.Combine(outDir, "library-manager.png"));
            var racingItem = field.Items.First(a => a.Id == racing.Id);
            var ok = Check(racingItem.Count == racingGames && field.Items.Any(a => a.Name == "Racing Game" && a.Count == 1), "genres list their game counts");

            ok &= Check(!field.Rename(field.Items.First(a => a.Id == dupe.Id), "racing"), "renaming to a name that's taken is refused (the window offers a merge)");
            var changed = field.Merge(field.Items.Where(a => a.Id == dupe.Id || a.Id == racing.Id).ToList(), field.Items.First(a => a.Id == racing.Id));
            ok &= Check(changed == 1 && db.Genres[dupe.Id] == null && db.Games[withDupe.Id].GenreIds.Contains(racing.Id) && !db.Games[withDupe.Id].GenreIds.Contains(dupe.Id),
                "merging moves the games to the kept value and removes the other");
            ok &= Check(field.Items.First(a => a.Id == racing.Id).Count == racingGames + 1, "the count follows");

            ok &= Check(field.Rename(field.Items.First(a => a.Id == racing.Id), "Racing Sim") && db.Genres[racing.Id].Name == "Racing Sim", "Rename");
            var tagField = model.Fields.First(a => a.Title == "Tags");
            var tag = db.Tags.Add("Temporary");
            var tagged = db.Games.First();
            tagged.TagIds = new List<Guid> { tag.Id };
            db.Games.Update(tagged);
            tagField.Refresh();
            ok &= Check(tagField.Remove(tagField.Items.Where(a => a.Id == tag.Id).ToList()) == 1 && db.Games[tagged.Id].TagIds == null && db.Tags[tag.Id] == null,
                "removing a tag takes it off its games");

            // An unused platform an emulator profile needs isn't "unused".
            var platformField = model.Fields.First(a => a.Title == "Platforms");
            var lonely = db.Platforms.Add("Lonely Platform");
            var needed = db.Platforms.Add("Emulated Only");
            var emulator = new SDK.Models.Emulator("Test Emulator")
            {
                CustomProfiles = new System.Collections.ObjectModel.ObservableCollection<SDK.Models.CustomEmulatorProfile>
                {
                    new SDK.Models.CustomEmulatorProfile { Name = "Default", Platforms = new List<Guid> { needed.Id } }
                }
            };
            db.Emulators.Add(emulator);
            var unused = platformField.Unused();
            ok &= Check(unused.Any(a => a.Id == lonely.Id) && unused.All(a => a.Id != needed.Id), "Remove Unused keeps platforms an emulator profile uses");
            platformField.Remove(unused.Where(a => a.Id == lonely.Id));
            ok &= Check(db.Platforms[lonely.Id] == null, "unused platform removed");
            db.Emulators.Remove(emulator);
            db.Platforms.Remove(needed);
            window.Close();
            Pump(100);
            return ok;
        }

        /// <summary>Fullscreen backgrounds wait until the selection rests, then fade, as upstream.</summary>
        /// <summary>Software Tools (edit, save, the Tools menu, starting one) and the About window.</summary>
        private static bool ToolsAndAboutTest(LibraryViewModel library, DesktopWindow desktop, string outDir)
        {
            var temp = Path.Combine(Path.GetTempPath(), "playnite-tools-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            var script = Path.Combine(temp, "tool.sh");
            var marker = Path.Combine(temp, "ran.txt");
            System.IO.File.WriteAllText(script, $"#!/bin/sh\necho \"$1\" > '{marker}'\n");
            System.IO.File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            var tools = new SoftwareToolsViewModel(library.Database);
            tools.AddTool();
            tools.SelectedTool.Name = "Marker Tool";
            tools.SelectedTool.Path = script;
            tools.SelectedTool.Arguments = "hello";
            tools.AddTool();
            tools.SelectedTool.Name = "Broken Tool";
            tools.SelectedTool.Path = Path.Combine(temp, "missing");
            var window = new SoftwareToolsWindow { DataContext = tools, Width = 820, Height = 460 };
            tools.SelectedTool = tools.Tools.First();
            Snapshot(window, Path.Combine(outDir, "software-tools.png"));
            tools.Save();
            window.Close();
            Pump(200);
            var ok = Check(library.Database.SoftwareApps.Count == 2 && library.Database.SoftwareApps.Any(a => a.Name == "Marker Tool" && a.Arguments == "hello"),
                "Save stores the software tools");

            var marked = library.Database.SoftwareApps.First(a => a.Name == "Marker Tool");
            library.StartSoftwareTool(marked.Id);
            for (var i = 0; i < 50 && !System.IO.File.Exists(marker); i++)
            {
                Pump(100);
            }

            ok &= Check(System.IO.File.Exists(marker) && System.IO.File.ReadAllText(marker).Trim() == "hello", "a tool starts with its arguments");
            library.StartSoftwareTool(library.Database.SoftwareApps.First(a => a.Name == "Broken Tool").Id);
            Pump(100);
            ok &= Check(library.StatusMessage.Contains("doesn't exist") && library.Notifications.Messages.Any(a => a.Id.StartsWith("tool:")),
                $"a tool that can't start says why ({library.StatusMessage})");
            library.Notifications.RemoveAll();

            var toolsMenu = desktop.FindControl<MenuItem>("ToolsMenu");
            toolsMenu.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, toolsMenu));
            var headers = toolsMenu.Items.OfType<MenuItem>().Select(a => a.Header as string).ToList();
            ok &= Check(headers.SequenceEqual(new[] { "Broken Tool", "Marker Tool", "Software Tools…" }), $"the Tools menu lists them ({string.Join(", ", headers)})");

            var about = new AboutWindow { Width = 560, Height = 560 };
            Snapshot(about, Path.Combine(outDir, "about.png"));
            ok &= Check(AboutWindow.ReadContributors().Length > 10, $"About lists upstream's contributors ({AboutWindow.ReadContributors().Length})");
            about.Close();

            // Check for Updates, with GitHub's answer faked: a newer release offers its download page.
            string opened = null;
            about = new AboutWindow { Width = 560, Height = 560, OpenUrl = url => opened = url };
            about.CheckForUpdate = () => System.Threading.Tasks.Task.FromResult(new Playnite.Linux.ReleaseInfo { Version = "9.9.9", Url = "https://example.invalid/r", IsNewer = true });
            about.Show();
            var checkTask = about.RunCheck();
            ok &= Check(checkTask.IsCompleted, "About's update check finished");
            var updateText = about.FindControl<TextBlock>("UpdateText").Text;
            var download = about.FindControl<Button>("DownloadButton");
            ok &= Check(updateText.Contains("9.9.9") && download.IsVisible, $"a newer release is offered ({updateText})");
            Snapshot(about, Path.Combine(outDir, "about-update.png"));
            download.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ok &= Check(opened == "https://example.invalid/r", $"Download opens the release page ({opened})");
            about.CheckForUpdate = () => System.Threading.Tasks.Task.FromResult(new Playnite.Linux.ReleaseInfo { Version = "0.0.1", Url = "x", IsNewer = false });
            about.RunCheck();
            updateText = about.FindControl<TextBlock>("UpdateText").Text;
            ok &= Check(updateText.Contains("latest") && !download.IsVisible, $"an up-to-date build says so ({updateText})");
            about.Close();

            foreach (var tool in library.Database.SoftwareApps.ToList())
            {
                library.Database.SoftwareApps.Remove(tool);
            }

            Directory.Delete(temp, true);
            return ok;
        }

        /// <summary>Edit Game › Media › Search the web: the term from the game, thumbnails in a grid, the chosen image.</summary>
        private static bool ImageSearchTest(LibraryViewModel library, string outDir)
        {
            var game = library.AllGames.First(a => a.Name == "Nebula Drift");
            var settings = new PlayniteSettings { WebImageSarchBackgroundTerm = "{Name} {Platform} screenshot" };
            var editor = new EditGameWindow { DataContext = library.CreateEditor(game.Id), AppSettings = settings };
            var model = (EditGameViewModel)editor.DataContext;
            var platform = model.Platforms.CheckedNames.FirstOrDefault();
            var ok = Check(editor.ImageSearchTerm(model.Cover) == "\"Nebula Drift\" cover"
                && editor.ImageSearchTerm(model.Background) == $"Nebula Drift {platform} screenshot".Trim(),
                $"search terms come from the settings and the game ({editor.ImageSearchTerm(model.Cover)} | {editor.ImageSearchTerm(model.Background)})");

            var asked = new List<string>();
            var covers = Directory.GetFiles(Path.Combine(outDir, "covers"), "*.png");
            var search = new ImageSearchViewModel("Cover image: search the web", "Nebula Drift cover", null, false)
            {
                SearchFunc = (term, safe, transparent, token) =>
                {
                    asked.Add(term);
                    return Task.FromResult(covers.Select((c, i) => new Playnite.Linux.WebImage
                    {
                        ImageUrl = "https://example.invalid/" + Path.GetFileName(c), ThumbnailUrl = c, Width = 600, Height = 900 + i, Title = Path.GetFileNameWithoutExtension(c)
                    }).ToList());
                },
                ThumbnailFunc = (url, token) => Task.FromResult(System.IO.File.ReadAllBytes(url))
            };
            var window = new ImageSearchWindow { DataContext = search, Width = 960, Height = 640 };
            Snapshot(window, Path.Combine(outDir, "image-search.png"));
            ok &= Check(asked.SequenceEqual(new[] { "Nebula Drift cover" }) && search.Results.Count == covers.Length
                && search.Results.All(a => a.Thumbnail != null), $"opening it searches and shows thumbnails ({search.Results.Count}, {search.StatusText})");
            search.SelectedResult = search.Results[1];
            var use = window.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Use image");
            Playnite.Linux.WebImage chosen = null;
            window.Closed += (_, _) => { };
            ok &= Check(use.IsEnabled, "Use image is enabled once one is selected");
            search.SearchTerm = "";
            WaitFor(search.Search());
            ok &= Check(search.Results.Count == 0 && search.StatusText == "Type what to search for.", "an empty search asks for words");
            window.Close();
            return ok && chosen == null;
        }

        /// <summary>Download Emulators: per platform, installed ones first, Install through the software centre or Flathub.</summary>
        private static bool DownloadEmulatorsTest(string outDir)
        {
            var opened = new List<string>();
            var appStream = true;
            var model = new DownloadEmulatorsViewModel
            {
                OpenUrl = opened.Add,
                HasAppStreamHandler = () => appStream,
                DetectInstalled = () => new List<Playnite.Linux.DetectedEmulator>
                {
                    new() { DefinitionId = "duckstation", Source = Playnite.Linux.EmulatorSource.Flatpak, FlatpakId = "org.duckstation.DuckStation" }
                }
            };
            var load = model.Load();
            for (var i = 0; i < 100 && !load.IsCompleted; i++)
            {
                Pump(50); // the load finishes on the UI thread: pump it rather than block it
            }
            var window = new DownloadEmulatorsWindow { DataContext = model, Width = 820, Height = 680 };
            model.FilterText = "playstation";
            Snapshot(window, Path.Combine(outDir, "download-emulators.png"));
            var ps1 = model.Groups.FirstOrDefault(a => a.Platform == "Sony PlayStation");
            var ok = Check(ps1 != null && ps1.Rows[0].Name == "DuckStation" && ps1.Rows[0].StatusText == "Installed (Flatpak)" && !ps1.Rows[0].CanInstall,
                $"installed emulators come first and say how ({ps1?.Rows.FirstOrDefault()?.StatusText})");
            var pcsx2 = model.Groups.SelectMany(a => a.Rows).First(a => a.Emulator.Id == "pcsx2");
            var installButton = window.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Content as string == "Install" && b.DataContext == pcsx2);
            installButton?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            appStream = false;
            model.Install(pcsx2);
            ok &= Check(opened.SequenceEqual(new[] { "appstream://net.pcsx2.PCSX2", "https://flathub.org/apps/net.pcsx2.PCSX2" }),
                $"Install opens the software centre, or Flathub without one ({string.Join(", ", opened)})");
            var linuxCount = model.Groups.Sum(a => a.Rows.Count);
            model.LinuxOnly = false;
            ok &= Check(model.Groups.Sum(a => a.Rows.Count) > linuxCount
                && model.Groups.SelectMany(a => a.Rows).Any(a => a.StatusText == "Windows only: runs with Wine"), "Linux builds only can be turned off");
            model.HideInstalled = true;
            ok &= Check(!model.Groups.SelectMany(a => a.Rows).Any(a => a.Emulator.IsInstalled), "Hide installed");
            model.FilterText = "no emulator is called this";
            ok &= Check(model.IsEmpty, "the filter can leave nothing");
            window.Close();
            return ok;
        }

        /// <summary>The bell in the top panel: a count, a panel listing problems, dismissing and clicking them.</summary>
        private static bool NotificationsTest(LibraryViewModel library, DesktopWindow window, string outDir)
        {
            var notifications = library.Notifications;
            notifications.RemoveAll();
            var revealed = 0;
            notifications.Add("import:Steam", "Steam: couldn't read libraryfolders.vdf", SDK.NotificationType.Error);
            notifications.Add("import:Steam", "Steam: the library folder is missing", SDK.NotificationType.Error);
            notifications.Add("import:Lutris", "Lutris: pga.db is locked", SDK.NotificationType.Error);
            notifications.Add("start:1", "Couldn't start Nebula Drift: the program is missing", SDK.NotificationType.Error, () => revealed++);
            notifications.Add("info", "Playnite updated 3 games from ES-DE.", SDK.NotificationType.Info);
            Pump(100);
            var ok = Check(notifications.Count == 4 && notifications.Messages.Count(a => a.Id == "import:Steam") == 1
                && notifications.Messages.First(a => a.Id == "import:Steam").Text.Contains("missing"), "a notification with the same id replaces the old one");
            notifications.RemoveWithPrefix("import:");
            Pump(50);
            ok &= Check(notifications.Count == 2, "a new library update clears the last one's errors");
            notifications.Add("import:Steam", "Steam: the library folder is missing", SDK.NotificationType.Error);

            window.Show();
            Pump(200);
            var bell = window.FindControl<Button>("NotificationsButton");
            var badge = bell.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(a => a.Text == "3");
            ok &= Check(badge != null && badge.IsEffectivelyVisible, "the bell shows the count");
            bell.Flyout.ShowAt(bell);
            Pump(300);
            Snapshot(window, Path.Combine(outDir, "notifications.png"));
            var root = (bell.Flyout as Flyout)?.Content as Control;
            var buttons = root?.GetVisualDescendants().OfType<Button>().ToList() ?? new List<Button>();
            var start = notifications.Messages.First(a => a.Id == "start:1");
            buttons.First(b => b.Command == start.ActivateCommand).Command.Execute(null);
            Pump(50);
            ok &= Check(revealed == 1 && !notifications.Messages.Contains(start), "clicking a notification runs its action and dismisses it");
            var info = notifications.Messages.First(a => a.Id == "info");
            buttons.First(b => b.Command == info.CloseCommand).Command.Execute(null);
            Pump(50);
            ok &= Check(notifications.Count == 1, "its × dismisses it");
            buttons.First(b => b.Content as string == "Dismiss all").Command.Execute(null);
            Pump(50);
            ok &= Check(notifications.Count == 0 && !badge.IsEffectivelyVisible, "Dismiss all empties the list and hides the count");
            bell.Flyout.Hide();
            Pump(100);
            return ok;
        }

        /// <summary>The tray menu: recent and favorite installed games, Open Playnite, Open Fullscreen Mode, Exit.</summary>
        private static bool TrayTest(PlayniteSession session)
        {
            Playnite.UI.Services.TrayService.OverrideHostAvailable(true);
            var played = new List<Guid>();
            var shown = 0;
            var exited = 0;
            var settings = session.AppSettings;
            var game = session.Database.Games.First(a => a.IsInstalled);
            game.LastActivity = DateTime.Now;
            game.Favorite = true;
            session.Database.Games.Update(game);
            settings.EnableTray = true;
            using var tray = new Playnite.UI.Services.TrayService(() => settings, () => session.Database.Games,
                () => shown++, () => { }, played.Add, () => exited++);
            tray.Update();
            var items = tray.Menu?.Items.OfType<NativeMenuItem>().Where(a => a is not NativeMenuItemSeparator).ToList() ?? new List<NativeMenuItem>();
            var headers = items.Select(a => a.Header).ToList();
            var ok = Check(headers.Contains(game.Name.Replace("_", "__")) && headers.Contains("Favorites")
                && headers.TakeLast(3).SequenceEqual(new[] { "Open Playnite", "Open Fullscreen Mode", "Exit" }),
                $"the tray menu lists recent games, favorites and the app commands ({string.Join(" | ", headers)})");
            ((INativeMenuItemExporterEventsImplBridge)items.First(a => a.Header == game.Name.Replace("_", "__"))).RaiseClicked();
            ((INativeMenuItemExporterEventsImplBridge)items.First(a => a.Header == "Open Playnite")).RaiseClicked();
            ((INativeMenuItemExporterEventsImplBridge)items.First(a => a.Header == "Exit")).RaiseClicked();
            ok &= Check(played.SequenceEqual(new[] { game.Id }) && shown == 1 && exited == 1, "its items play the game, show the window and exit");
            settings.EnableTray = false;
            tray.Update();
            ok &= Check(!tray.IsShown && tray.Menu == null, "turning the tray icon off removes it");
            Playnite.UI.Services.TrayService.OverrideHostAvailable(false);
            return ok;
        }

        /// <summary>Holding the middle button and dragging scrolls the library list without selecting anything.</summary>
        private static bool MiddleDragTest(DesktopViewModel model, DesktopWindow window)
        {
            var oldType = model.ViewType;
            var (oldWidth, oldHeight) = (window.Width, window.Height);
            model.ViewType = SDK.DesktopView.Details;
            window.Width = 1000;
            var oldMin = window.MinHeight;
            window.MinHeight = 0;
            window.Height = 300;
            window.Show();
            Pump(200);
            window.UpdateLayout();
            var list = window.FindControl<ListBox>("DetailsList");
            var scroller = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            scroller.Offset = default;
            Pump(50);
            var selected = model.Library.SelectedGame;
            var maxOffset = scroller.Extent.Height - scroller.Viewport.Height;
            scroller.Offset = new Vector(0, maxOffset / 2);
            Pump(50);
            var origin = list.TranslatePoint(new Point(list.Bounds.Width / 2, list.Bounds.Height / 2), window) ?? default;
            window.MouseDown(origin, MouseButton.Middle, RawInputModifiers.MiddleMouseButton);
            window.MouseMove(origin - new Point(0, 40), RawInputModifiers.MiddleMouseButton);
            // The headless pump doesn't run timers: step the autoscroll as its timer would.
            var autoscroll = MiddleDragScroll.For(list);
            void Hold(int ms)
            {
                for (var t = 0; t < ms; t += 15)
                {
                    autoscroll?.Advance(0.015);
                }

                Pump(20);
            }

            var before = scroller.Offset.Y;
            Hold(150);
            var during = scroller.Offset.Y;
            Hold(150);
            var later = scroller.Offset.Y;
            var ok = Check(maxOffset > 0 && during < before && later < during,
                $"holding the middle button with the pointer moved up keeps scrolling up ({before:0} → {during:0} → {later:0})");
            window.MouseMove(origin + new Point(0, 40), RawInputModifiers.MiddleMouseButton);
            var turn = scroller.Offset.Y;
            Hold(150);
            ok &= Check(scroller.Offset.Y > turn, $"moving the pointer below where it was pressed scrolls down ({turn:0} → {scroller.Offset.Y:0})");
            window.MouseUp(origin + new Point(0, 40), MouseButton.Middle, RawInputModifiers.None);
            Pump(50);
            var released = scroller.Offset.Y;
            Hold(150);
            ok &= Check(scroller.Offset.Y == released && autoscroll?.IsScrolling == false, "releasing the button stops it");
            ok &= Check(model.Library.SelectedGame == selected, "and doesn't change the selection");
            ok &= Check(MiddleDragScroll.Speed(5) == 0 && MiddleDragScroll.Speed(-50) < 0 && MiddleDragScroll.Speed(150) > MiddleDragScroll.Speed(50),
                "a small wobble doesn't scroll; further away is faster");
            model.ViewType = oldType;
            window.Width = oldWidth;
            window.Height = oldHeight;
            window.MinHeight = oldMin;
            Pump(100);
            return ok;
        }

        /// <summary>Ctrl+F: games by name or initials, commands with #, Enter goes to the game even when a filter hides it.</summary>
        private static bool SearchWindowTest(LibraryViewModel library, DesktopWindow desktop, string outDir)
        {
            var model = desktop.CreateSearch();
            var ok = Check(model.Heading == "Recently played", "with nothing typed it shows recently played games");
            model.SearchTerm = "hollow lant";
            ok &= Check(model.Results.FirstOrDefault()?.Title == "Hollow Lantern", $"a game is found by name ({string.Join(", ", model.Results.Select(a => a.Title))})");
            model.SearchTerm = "nd";
            ok &= Check(model.Results.Any(a => a.Title == "Nebula Drift"), "initials find a game");
            model.SearchTerm = "#emul";
            ok &= Check(model.Results.Count > 0 && model.Results.All(a => a.IsCommand) && model.Results.Any(a => a.Title == "Configure Emulators…"),
                "# lists matching commands only");
            model.SearchTerm = "Iron Meadow";
            model.IncludeHidden = true;
            var window = new SearchWindow { DataContext = model, Width = 680, Height = 520 };
            model.SearchTerm = "";
            model.SearchTerm = "o";
            Snapshot(window, Path.Combine(outDir, "search.png"));

            // Go to a game the current filter hides: the filter is cleared and the game selected.
            library.Filters.Groups.First(a => a.Title == "Platform").Options.First(a => a.Name == "PC (Linux)").IsChecked = true;
            Pump(100);
            var hidden = library.AllGames.First(g => !library.Games.Contains(g) && !g.Game.Hidden);
            model.SearchTerm = hidden.Name;
            ok &= Check(model.SelectedResult?.Game?.Id == hidden.Id, $"the closest match is selected ({model.SelectedResult?.Title})");
            model.Activate();
            Pump(100);
            ok &= Check(library.SelectedGame?.Id == hidden.Id && library.Games.Any(a => a.Id == hidden.Id), "Enter goes to the game, clearing the filter that hid it");
            library.Filters.Clear();
            window.Close();
            return ok;
        }

        /// <summary>Settings › Backup, and the window a backup or restore runs in at startup.</summary>
        private static bool BackupTest(PlayniteSession session, string outDir)
        {
            var settings = session.AppSettings;
            var model = new NullShell().CreateSettings();
            var page = model.AllPages.First(a => a.Title == "Backup");
            var auto = page.Items.OfType<ChoiceSetting>().First(a => a.Title == "Back up automatically");
            var was = settings.AutoBackupEnabled;
            auto.IsOn = true;
            var ok = Check(page.IsBackupPage && settings.AutoBackupEnabled, "Settings › Backup turns scheduled backups on");
            ok &= Check(model.BackupFolder == Playnite.Linux.DataBackup.DefaultFolder && settings.AutoBackupDir == null, "the backup folder defaults to ~/Documents/Playnite Backups");
            model.SelectedPage = page;
            var settingsWindow = new SettingsWindow { DataContext = model, Width = 1000, Height = 760 };
            Snapshot(settingsWindow, Path.Combine(outDir, "settings-backup.png"));
            model.Cancel();
            settingsWindow.Close();
            ok &= Check(settings.AutoBackupEnabled == was, "Cancel puts it back");

            // A backup of a closed library (the handover makes sure of that), then a restore of something that isn't a backup.
            var temp = Path.Combine(Path.GetTempPath(), "pn-backup-" + Guid.NewGuid().ToString("N"));
            var data = Path.Combine(temp, "data");
            Directory.CreateDirectory(Path.Combine(data, "library"));
            File.WriteAllText(Path.Combine(data, "config.json"), "{}");
            File.WriteAllText(Path.Combine(data, "library", "games.db"), "db");
            var zip = Path.Combine(temp, "out", "backup.zip");
            var backup = new DataActionViewModel(new Playnite.Linux.PendingDataAction { Backup = Playnite.Linux.DataBackup.ManualOptions(data, Path.Combine(data, "library"), zip, false) });
            var window = new DataActionWindow { DataContext = backup };
            Snapshot(window, Path.Combine(outDir, "backup-progress.png"));
            var run = backup.Run();
            for (var i = 0; i < 100 && !run.IsCompleted; i++)
            {
                Pump(50);
            }

            ok &= Check(run.Result && File.Exists(zip) && backup.ResultMessage.Contains(zip), $"the backup runs and says where it went ({backup.ResultMessage})");
            window.Close();

            File.WriteAllText(Path.Combine(temp, "not-a-backup.zip"), "nope");
            var restore = new DataActionViewModel(new Playnite.Linux.PendingDataAction
            {
                Restore = new BackupRestoreOptions { BackupFile = Path.Combine(temp, "not-a-backup.zip"), DataDir = data, LibraryDir = Path.Combine(data, "library"), RestoreItems = new List<BackupDataItem> { BackupDataItem.Library } }
            });
            window = new DataActionWindow { DataContext = restore };
            run = restore.Run();
            for (var i = 0; i < 100 && !run.IsCompleted; i++)
            {
                Pump(50);
            }

            ok &= Check(!run.Result && restore.Failed && File.ReadAllText(Path.Combine(data, "library", "games.db")) == "db",
                $"a bad file fails the restore and leaves the library alone ({restore.Status})");
            Snapshot(window, Path.Combine(outDir, "restore-failed.png"));
            window.Close();
            Directory.Delete(temp, true);
            return ok;
        }

        private sealed class FakeMetadataSource : Playnite.Metadata.IMetadataSource
        {
            public string Id { get; init; }
            public string Name { get; init; }
            public bool IsReady { get; init; } = true;
            public Func<Game, Playnite.Metadata.FetchedMetadata> Data { get; init; }
            public Playnite.Metadata.FetchedMetadata Fetch(Game game, System.Threading.CancellationToken cancelToken) => Data?.Invoke(game);
        }

        /// <summary>Library › Download Metadata…: games, only empty or replace, fields and the source asked first.</summary>
        private static bool DownloadMetadataWindowTest(PlayniteSession session, LibraryViewModel library, string outDir)
        {
            var settings = session.AppSettings;
            var steam = new FakeMetadataSource { Id = "steam", Name = "Steam Store", Data = g => new Playnite.Metadata.FetchedMetadata { Description = $"Steam about {g.Name}.", Genres = { "Action" } } };
            var igdb = new FakeMetadataSource { Id = "igdb", Name = "IGDB", Data = g => new Playnite.Metadata.FetchedMetadata { Description = $"IGDB about {g.Name}.", Genres = { "Puzzle" } } };
            var oldMetadata = library.Metadata;
            library.Metadata = new Playnite.Metadata.MetadataUpdater(session.Database, new Playnite.Metadata.IMetadataSource[] { steam, igdb }) { GetBytes = _ => null };
            var oldSpacing = library.MetadataRequestSpacing;
            library.MetadataRequestSpacing = TimeSpan.Zero;
            var desktopModel = new DesktopViewModel(library, new NullShell(), settings);
            var games = library.Games.Take(2).ToList();
            library.SelectedGame = games[0];
            library.SelectedGames = games;
            var model = desktopModel.CreateMetadataDownload();
            var ok = Check(model.IsSelected && model.GameCount == 2, $"with games selected the window starts on them ({model.GamesChoice}, {model.GameCount})");
            ok &= Check(model.OnlyEmpty, "it only fills empty fields unless asked to replace");
            ok &= Check(model.Fields.First(a => a.Field == "Icon").IsAvailable, "icons have a source now (SteamGridDB)");
            var window = new DownloadMetadataWindow { DataContext = model, Width = 760, Height = 720 };
            Snapshot(window, Path.Combine(outDir, "download-metadata.png"));

            model.SetAll(false);
            model.Fields.First(a => a.Field == "Description").IsOn = true;
            var genre = model.Fields.First(a => a.Field == "Genre");
            genre.IsOn = true;
            genre.Source = genre.SourceOptions.First(a => a.Id == "igdb");
            model.Overwrite = true;
            var options = model.Accept();
            ok &= Check(settings.Linux.MetadataFieldSources.TryGetValue("Genre", out var first) && first == "igdb"
                && !SettingsViewModel.IsMetadataFieldEnabled(settings, "Tag") && SettingsViewModel.IsMetadataFieldEnabled(settings, "Description"),
                "the window's choices are kept (fields shared with Settings › Metadata)");

            var task = desktopModel.StartMetadataDownload(model, options);
            for (var i = 0; i < 100 && !task.IsCompleted; i++)
            {
                Pump(50);
            }

            var updated = games.Select(g => session.Database.Games[g.Id]).ToList();
            ok &= Check(updated.All(g => g.Description == $"Steam about {g.Name}." && g.GenreIds.Select(id => session.Database.Genres[id].Name).SequenceEqual(new[] { "Puzzle" })),
                $"replace mode overwrote both selected games, genres from IGDB first ({library.StatusMessage})");
            var other = session.Database.Games[library.AllGames.First(g => !games.Contains(g)).Id];
            ok &= Check(other.Description?.StartsWith("Steam about") != true, "games not chosen are left alone");

            // Back to the defaults for the checks that follow.
            settings.MetadataSettings = Playnite.Metadata.MetadataDownloaderSettings.GetDefaultSettings();
            settings.Linux.MetadataFieldSources = new Dictionary<string, string>();
            library.Metadata = oldMetadata;
            library.MetadataRequestSpacing = oldSpacing;
            library.SelectedGames = Array.Empty<GameViewModel>();
            window.Close();
            return ok;
        }

        /// <summary>Real key presses reach the fullscreen view (arrows move the selection) even with nothing focused.</summary>
        private static bool FullscreenKeyboardTest(LibraryViewModel library, FullscreenWindow window)
        {
            window.Show();
            Pump(50);
            var start = library.SelectedGame;
            window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
            window.KeyRelease(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
            Pump(50);
            var ok = Check(library.SelectedGame != null && library.SelectedGame != start,
                $"the right arrow moves the fullscreen selection (focused: {window.FocusManager?.GetFocusedElement()?.GetType().Name ?? "nothing"})");
            window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
            window.KeyRelease(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
            Pump(50);
            ok &= Check(library.SelectedGame == start, "the left arrow moves it back");
            var switches = NullShell.DesktopSwitches;
            window.KeyPress(Key.F11, RawInputModifiers.None, PhysicalKey.F11, null);
            window.KeyRelease(Key.F11, RawInputModifiers.None, PhysicalKey.F11, null);
            Pump(50);
            ok &= Check(NullShell.DesktopSwitches == switches + 1, "F11 goes back to desktop mode");
            return ok;
        }

        private static bool BackgroundFadeTest(LibraryViewModel library, FullscreenWindow window)
        {
            var backdrop = window.FindControl<FadeImage>("Backdrop");
            var withBackgrounds = library.Games.Where(g => g.Game.BackgroundImage != null).Take(3).ToList();
            if (backdrop == null || withBackgrounds.Count < 3)
            {
                return Check(false, $"fullscreen backdrop and 3 games with backgrounds ({withBackgrounds.Count})");
            }

            library.SelectedGame = withBackgrounds[0];
            Pump(700);
            var first = withBackgrounds[0].Background;
            var ok = Check(first != null && ReferenceEquals(backdrop.Shown, first), $"the selected game's background shows (bg {first != null}, src {backdrop.Source != null}, shown {backdrop.Shown != null}, same {ReferenceEquals(backdrop.Source, first)})");
            library.SelectedGame = withBackgrounds[1];
            Pump(100);
            library.SelectedGame = withBackgrounds[2];
            Pump(100);
            ok &= Check(ReferenceEquals(backdrop.Shown, first), "scrolling past games doesn't switch the background yet");
            Pump(600);
            ok &= Check(withBackgrounds[2].Background != null && ReferenceEquals(backdrop.Shown, withBackgrounds[2].Background),
                "the game you stop on fades in");
            return ok;
        }

        /// <summary>First-time setup: shown on a fresh install, choices go to the settings, no import before Finish.</summary>
        private static bool FirstRunTest(PlayniteSession session, string outDir)
        {
            var ok = Check(session.IsFirstRun && !session.AppSettings.FirstTimeWizardComplete, "a fresh install starts with the first-time setup");
            var settings = session.AppSettings.GetClone();
            var model = new FirstRunViewModel(settings, session.Importer.Libraries, () => null);
            var window = new FirstRunWindow { DataContext = model, Width = 760, Height = 680 };
            ok &= Check(model.DownloadMetadata, "metadata for new games starts on in first-time setup");
            Snapshot(window, Path.Combine(outDir, "first-run-welcome.png"));
            model.Next();
            Snapshot(window, Path.Combine(outDir, "first-run-libraries.png"));
            ok &= Check(model.Libraries.All(a => a.Include == a.IsFound), "libraries found on this computer start checked, others not");
            foreach (var library in model.Libraries)
            {
                library.Include = library.Library is SteamLibrary;
            }

            model.Next();
            Snapshot(window, Path.Combine(outDir, "first-run-metadata.png"));
            model.TestIgdb().Wait();
            ok &= Check(model.IgdbStatus?.StartsWith("Enter both") == true, "Test without credentials asks for them (and contacts nothing)");
            model.IgdbClientId = " client-id ";
            model.IgdbClientSecret = "secret";
            model.Next();
            Snapshot(window, Path.Combine(outDir, "first-run-finish.png"));
            ok &= Check(model.IsFinish && model.Summary.Contains("import your games from Steam") && model.Summary.Contains("then IGDB"), "the last page says what Finish will import and the source order");
            model.Apply();
            var steamId = session.Importer.Libraries.OfType<SteamLibrary>().First().Id;
            ok &= Check(settings.Linux.IgdbClientId == "client-id" && settings.Linux.IgdbClientSecret == "secret" && settings.Linux.DownloadMetadataForNewGames
                    && settings.Linux.IsLibraryEnabled(steamId) && session.Importer.Libraries.Where(a => a.Id != steamId).All(a => !settings.Linux.IsLibraryEnabled(a.Id)),
                "the choices are saved to the settings (credentials trimmed, unchosen libraries off)");
            ok &= Check(session.Database.Games.Count == 0, "nothing is imported before Finish");
            model.Back();
            ok &= Check(model.IsMetadata, "Back");
            window.Close();
            return ok;
        }

        /// <summary>Pin groups to the top of a grouping (PC platforms first), reorder and unpin them.</summary>
        private static bool PinnedGroupsTest(DesktopViewModel model, DesktopWindow window, string outDir)
        {
            var library = model.Library;
            library.Filters.Clear();
            library.GroupBy = SDK.Models.GroupableField.Platform;
            Pump(200);
            List<GameGroupHeader> Headers() => library.DisplayItems.OfType<GameGroupHeader>().ToList();
            var natural = Headers().Select(a => a.Title).ToList();
            var linux = Headers().First(a => a.Title == "PC (Linux)");
            var windows = Headers().First(a => a.Title == "PC (Windows)");
            var saves = 0;
            library.PinsChanged = () => saves++;
            library.SetPinned(windows, true);
            library.SetPinned(Headers().First(a => a.Title == "PC (Linux)"), true);
            var pinSaved = Check(saves == 2, "each pin is saved right away, not only when Playnite exits");
            var titles = Headers().Select(a => a.Title).ToList();
            var ok = pinSaved & Check(titles.Take(2).SequenceEqual(new[] { "PC (Windows)", "PC (Linux)" }) && Headers().Take(2).All(a => a.IsPinned) && !Headers()[2].IsPinned,
                $"pinned groups come first, in pin order ({string.Join(", ", titles.Take(3))})");
            Snapshot(window, Path.Combine(outDir, "desktop-pinned-groups.png"));
            library.MovePinned(Headers().First(a => a.Title == "PC (Linux)"), -1);
            ok &= Check(Headers().Select(a => a.Title).Take(2).SequenceEqual(new[] { "PC (Linux)", "PC (Windows)" }), "Move Up reorders the pinned groups");
            ok &= Check(!library.CanMovePinned(Headers()[0], -1) && library.CanMovePinned(Headers()[0], 1), "the first pinned group can only move down");

            library.GroupBy = SDK.Models.GroupableField.Genre;
            Pump(100);
            ok &= Check(Headers().All(a => !a.IsPinned), "pins belong to one grouping field");
            library.GroupBy = SDK.Models.GroupableField.Platform;
            Pump(100);
            ok &= Check(Headers()[0].Title == "PC (Linux)" && Headers()[0].IsPinned, "and come back with it");

            library.SetPinned(Headers().First(a => a.Title == "PC (Linux)"), false);
            library.SetPinned(Headers().First(a => a.Title == "PC (Windows)"), false);
            ok &= Check(Headers().Select(a => a.Title).SequenceEqual(natural), "unpinning restores the usual order");
            library.GroupBy = SDK.Models.GroupableField.None;
            Pump(100);
            return ok;
        }

        /// <summary>Settings › Appearance › Font: the options, and applying one to open windows.</summary>
        private static bool ThemesTest(DesktopWindow desktop, FullscreenWindow fullscreen, string outDir)
        {
            static string ColorOf(Control control, string key) =>
                control.TryFindResource(key, control.ActualThemeVariant, out var value) && value is Avalonia.Media.ISolidColorBrush brush ? brush.Color.ToString() : null;

            var desktopThemes = Playnite.UI.Services.Themes.Available(SDK.ApplicationMode.Desktop);
            var fullscreenThemes = Playnite.UI.Services.Themes.Available(SDK.ApplicationMode.Fullscreen);
            var ok = Check(desktopThemes.Select(a => a.Name).SequenceEqual(new[] { "Default", "Ember", "Slate" }),
                $"built-in desktop themes listed, default first ({string.Join(", ", desktopThemes.Select(a => a.Name))})");
            ok &= Check(fullscreenThemes.Select(a => a.Name).SequenceEqual(new[] { "Default", "Ember", "Slate" }),
                $"built-in fullscreen themes listed ({string.Join(", ", fullscreenThemes.Select(a => a.Name))})");
            foreach (var theme in desktopThemes.Concat(fullscreenThemes).Where(a => !a.IsDefault))
            {
                string error = null;
                try
                {
                    Playnite.UI.Services.Themes.Load(theme.Manifest);
                }
                catch (Exception e)
                {
                    error = e.Message;
                }

                ok &= Check(error == null, $"theme {theme.Manifest.Mode} {theme.Name} loads ({error})");
            }

            // Desktop: on the application, so every desktop window and dialog follows.
            var app = Application.Current;
            var before = ColorOf(desktop, "PnAccent");
            var ember = Playnite.UI.Services.Themes.Resolve(SDK.ApplicationMode.Desktop, desktopThemes.First(a => a.Name == "Ember").Id, out var desktopError);
            app.Styles.Add(ember);
            Pump(200);
            ok &= Check(desktopError == null && ColorOf(desktop, "PnAccent") == "#ffd9822b", $"a desktop theme changes the open window's colours right away ({before} -> {ColorOf(desktop, "PnAccent")})");
            Snapshot(desktop, Path.Combine(outDir, "theme-desktop-ember.png"));
            app.Styles.Remove(ember);
            Pump(100);
            ok &= Check(ColorOf(desktop, "PnAccent") == before, "removing it brings the default back");

            // Fullscreen: on the fullscreen window only.
            var slate = Playnite.UI.Services.Themes.Resolve(SDK.ApplicationMode.Fullscreen, fullscreenThemes.First(a => a.Name == "Slate").Id, out var fullscreenError);
            fullscreen.Styles.Add(slate);
            Pump(200);
            ok &= Check(fullscreenError == null && (fullscreen.Background as Avalonia.Media.ISolidColorBrush)?.Color.ToString() == "#ff15171a",
                $"a fullscreen theme recolours fullscreen mode ({fullscreen.Background})");
            ok &= Check(ColorOf(desktop, "FsBackground") == "#ff0d1225", "and leaves the desktop window alone");
            Snapshot(fullscreen, Path.Combine(outDir, "theme-fullscreen-slate.png"));
            fullscreen.Styles.Remove(slate);
            Pump(100);

            // A user's theme with a mistake: the default look stays and the reason is given. Upstream (WPF) themes are left out.
            var userDir = Path.Combine(PlaynitePaths.ThemesUserDataPath, "Desktop");
            var broken = Path.Combine(userDir, "Broken");
            var wpf = Path.Combine(userDir, "WindowsTheme");
            Directory.CreateDirectory(broken);
            Directory.CreateDirectory(wpf);
            File.WriteAllText(Path.Combine(broken, "theme.yaml"), "Id: test_broken\nName: Broken\nAuthor: me\nVersion: 1.0\nMode: Desktop\nThemeApiVersion: 3.0.0\n");
            File.WriteAllText(Path.Combine(broken, "Theme.axaml"), "<Styles xmlns=\"https://github.com/avaloniaui\"><Style Selector=\"Button\"><Setter Property=\"NoSuchProperty\" Value=\"1\" /></Style></Styles>");
            File.WriteAllText(Path.Combine(wpf, "theme.yaml"), "Id: test_wpf\nName: Old WPF Theme\nAuthor: me\nVersion: 1.0\nMode: Desktop\nThemeApiVersion: 2.9.0\n");
            var withUser = Playnite.UI.Services.Themes.Available(SDK.ApplicationMode.Desktop);
            ok &= Check(withUser.Any(a => a.Name == "Broken") && withUser.All(a => a.Name != "Old WPF Theme"), "user themes listed, WPF themes left out");
            ok &= Check(Playnite.UI.Services.Themes.Incompatible(SDK.ApplicationMode.Desktop).Contains("Old WPF Theme"), "and named as incompatible");
            var failed = Playnite.UI.Services.Themes.Resolve(SDK.ApplicationMode.Desktop, "test_broken", out var brokenError);
            ok &= Check(failed == null && brokenError?.Contains("Broken") == true, $"a broken theme falls back with the reason ({brokenError})");
            Directory.Delete(broken, true);
            Directory.Delete(wpf, true);
            return ok;
        }

        private static bool FontTest(DesktopWindow window, string outDir)
        {
            var options = SettingsViewModel.FontOptions(new[] { "Noto Sans", "Inter", "Fira Sans" });
            var ok = Check(options[0].Label == "Inter (default)" && (string)options[0].Value == string.Empty
                    && options[1].Label.Contains("not installed") && (string)options[1].Value == "Trebuchet MS"
                    && options.Skip(2).Select(a => a.Label).SequenceEqual(new[] { "Fira Sans", "Noto Sans" }),
                "font choices: Inter, Windows Playnite's Trebuchet MS (marked if missing), then installed fonts");
            ok &= Check(SettingsViewModel.FontOptions(new[] { "Trebuchet MS" })[1].Label == "Trebuchet MS (Windows Playnite's font)", "an installed Trebuchet MS isn't marked missing");

            var app = (App)Application.Current;
            var installed = FontManager.Current.SystemFonts.Select(a => a.Name).FirstOrDefault(a => a != "Inter");
            if (installed == null)
            {
                return Check(false, "a system font to test with");
            }

            var before = window.FontFamily.Name;
            app.ApplyFont(installed);
            Pump(100);
            ok &= Check(window.FontFamily.Name == installed, $"picking a font changes the open window ({before} -> {window.FontFamily.Name})");
            app.ApplyFont("No Such Font 123");
            Pump(100);
            ok &= Check(window.FontFamily.Name == before, "a font that isn't installed keeps the default");
            app.ApplyFont(null);
            Pump(100);
            return ok;
        }

        private static bool GroupingTest(PlayniteSession session, DesktopViewModel model, DesktopWindow window, string outDir)
        {
            var library = model.Library;
            bool ok0;
            // At startup (grouping restored from the settings after the library's first refresh), the selected game
            // is the one at the top of the list: the first of the first pinned group, not the first by name.
            {
                var settings = new PlayniteSettings();
                settings.ViewSettings.GroupingOrder = SDK.Models.GroupableField.Genre;
                var pins = new Dictionary<string, List<string>>();
                var fresh = new LibraryViewModel(session.Library, session.Launcher, session.Importer) { PinnedGroupsStore = () => pins };
                var firstByName = fresh.SelectedGame;
                _ = new DesktopViewModel(fresh, new NullShell(), settings);
                var top = fresh.DisplayItems.OfType<GameViewModel>().FirstOrDefault();
                ok0 = Check(top != null && fresh.SelectedGame == top,
                    $"at startup, grouped, the top game is selected ({fresh.SelectedGame?.Name}, top {top?.Name}, first by name {firstByName?.Name})");
                var lastGroup = fresh.DisplayItems.OfType<GameGroupHeader>().Last();
                fresh.SetPinned(lastGroup, true);
                fresh.Refresh();
                top = fresh.DisplayItems.OfType<GameViewModel>().FirstOrDefault();
                ok0 &= Check(fresh.DisplayItems.First() == lastGroup && fresh.SelectedGame == top,
                    $"with a group pinned, the selection is the pinned group's first game ({fresh.SelectedGame?.Name}, top {top?.Name})");
                fresh.SelectedGame = fresh.DisplayItems.OfType<GameViewModel>().Last();
                var chosen = fresh.SelectedGame;
                fresh.SetPinned(lastGroup, false);
                fresh.Refresh();
                ok0 &= Check(fresh.SelectedGame == chosen, "a game the user picked stays selected when the grouping changes");
            }

            library.GroupBy = SDK.Models.GroupableField.Genre;
            var headers = library.DisplayItems.OfType<GameGroupHeader>().ToList();
            var ok = ok0;
            ok &= Check(headers.Count > 1 && headers.Last().Title == "No genre" || headers.All(a => a.Title != "No genre"),
                $"games grouped by genre, no-genre group last ({string.Join(", ", headers.Select(a => a.Title))})");
            ok &= Check(library.DisplayItems.First() is GameGroupHeader, "list starts with a group header");
            var action = headers.FirstOrDefault(a => a.Title == "Action");
            ok &= Check(action != null && action.Count == library.Games.Count(g => g.GenresText.Contains("Action")), "group counts its games");
            library.SelectedGame = library.Games.First(a => a.Name == "Nebula Drift");
            Snapshot(window, Path.Combine(outDir, "desktop-grouped.png"));

            // A plain mouse click (press and release) on a header folds it and unfolds it again.
            bool ClickHeader(string key)
            {
                Pump(300);
                var button = window.GetVisualDescendants().OfType<Button>()
                    .FirstOrDefault(b => b.Classes.Contains("groupheader") && b.IsEffectivelyVisible && b.DataContext is GameGroupHeader h && h.Key == key);
                if (button == null)
                {
                    return false;
                }

                var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window).Value;
                window.MouseMove(center);
                window.MouseDown(center, Avalonia.Input.MouseButton.Left);
                Pump(30);
                window.MouseUp(center, Avalonia.Input.MouseButton.Left);
                Pump(300);
                return true;
            }

            bool Collapsed(string key) => library.DisplayItems.OfType<GameGroupHeader>().First(a => a.Key == key).IsCollapsed;
            ok &= Check(ClickHeader(action.Key) && Collapsed(action.Key), "a click on a group header collapses it");
            ok &= Check(ClickHeader(action.Key) && !Collapsed(action.Key), "a second click expands it");
            ok &= Check(library.SelectedGame?.Name == "Nebula Drift", "clicking a header leaves the selected game alone");

            // Collapsing a group keeps the list where it is, even when the selected game is further down.
            {
                var height = window.Height;
                window.Height = 450; // so the list scrolls
                Pump(300);
                var list = window.FindControl<ListBox>("DetailsList");
                var scroller = list.GetVisualDescendants().OfType<ScrollViewer>().First();
                var last = library.DisplayItems.OfType<GameViewModel>().Last();
                library.SelectedGame = last;
                Pump(300);
                var canScroll = scroller.Extent.Height > scroller.Viewport.Height + 1;
                scroller.Offset = new Vector(0, 0);
                Pump(300);
                var first = library.DisplayItems.OfType<GameGroupHeader>().First(a => a.Title == "Adventure");
                var clicked = ClickHeader(first.Key);
                var offset = scroller.Offset.Y;
                ok &= Check(clicked && Collapsed(first.Key) && offset < 1 && canScroll,
                    $"collapsing a group doesn't scroll to the selected game (offset {offset:0}, list scrolls: {canScroll})");
                ok &= Check(library.SelectedGame == last, "and the selected game stays selected");
                ClickHeader(first.Key);
                window.Height = height;
                library.SelectedGame = library.Games.First(a => a.Name == "Nebula Drift");
                Pump(300);
            }

            library.ToggleGroup(action);
            ok &= Check(action.IsCollapsed || library.DisplayItems.OfType<GameGroupHeader>().First(a => a.Key == action.Key).IsCollapsed, "header collapses");
            var afterCollapse = library.DisplayItems.SkipWhile(a => !(a is GameGroupHeader h && h.Key == action.Key)).Skip(1).FirstOrDefault();
            ok &= Check(afterCollapse is null or GameGroupHeader, "collapsed group hides its games");
            library.ToggleGroup(library.DisplayItems.OfType<GameGroupHeader>().First(a => a.Key == action.Key));

            model.ViewType = SDK.DesktopView.Grid;
            library.GroupBy = SDK.Models.GroupableField.InstallationStatus;
            ok &= Check(library.DisplayItems.OfType<GameGroupHeader>().Select(a => a.Title).SequenceEqual(new[] { "Installed", "Not installed" }), "installation status groups");
            model.IsExplorerVisible = true;
            model.ExplorerGroup = library.Filters.Groups.First(a => a.Title == "Platform");
            model.ExplorerSelect(model.ExplorerGroup.Options.First(a => a.Name == "PC (Linux)"));
            ok &= Check(library.Games.All(a => a.Platforms.Contains("PC (Linux)")), "explorer shows only the picked platform");
            Snapshot(window, Path.Combine(outDir, "desktop-grid-grouped-explorer.png"));
            model.ExplorerSelect(null);
            ok &= Check(!library.Filters.IsActive, "explorer 'All' clears it");

            model.IsExplorerVisible = false;
            library.GroupBy = SDK.Models.GroupableField.None;
            ok &= Check(library.DisplayItems.SequenceEqual(library.Games), "no grouping lists just the games");
            model.ViewType = SDK.DesktopView.Details;
            return ok;
        }

        /// <summary>Save and Cancel, start at login, metadata fields and sorting names.</summary>
        private static bool SettingsPagesTest(PlayniteSession session)
        {
            var settings = session.AppSettings;
            var model = new NullShell().CreateSettings();
            ChoiceSetting Find(string page, string title) =>
                model.AllPages.First(a => a.Title == page).Items.OfType<ChoiceSetting>().First(a => a.Title == title);

            var wasFullscreen = settings.StartInFullscreen;
            Find("General", "Start in fullscreen mode").IsOn = !wasFullscreen;
            Find("Details View", "Genres").IsOn = false;
            Find("Grid View", "Cover shape").Selected = Find("Grid View", "Cover shape").Options.First(a => (string)a.Value == "16:9");
            var ok = Check(settings.StartInFullscreen != wasFullscreen && !settings.DetailsVisibility.Genres && settings.GridItemHeightRatio == 9,
                "settings change while the window is open");
            model.Cancel();
            ok &= Check(settings.StartInFullscreen == wasFullscreen && settings.DetailsVisibility.Genres && settings.GridItemHeightRatio == 4,
                "Cancel puts settings back, nested ones too");

            model = new NullShell().CreateSettings();
            Find("General", "Start Playnite when I log in").IsOn = true;
            model.Save();
            var entry = SettingsViewModel.AutostartPath;
            ok &= Check(File.Exists(entry) && File.ReadAllText(entry).Contains("Exec="), "start at login writes an autostart entry");
            Find("General", "Start Playnite when I log in").IsOn = false;
            model.Save();
            ok &= Check(!File.Exists(entry), "turning it off removes the entry");

            var esDeToggle = Find("Libraries", "Bring in ES-DE's game data");
            ok &= Check(esDeToggle.IsOn && settings.Linux.SyncEsDe, "ES-DE sync is on by default (Libraries page)");
            esDeToggle.IsOn = false;
            ok &= Check(!settings.Linux.SyncEsDe, "ES-DE sync can be turned off");
            esDeToggle.IsOn = true;

            model.SetAllMetadataFields(false);
            ok &= Check(!SettingsViewModel.IsMetadataFieldEnabled(settings, "Description") && !SettingsViewModel.IsMetadataFieldEnabled(settings, "CoverImage"),
                "deselect all turns metadata fields off");
            model.SetAllMetadataFields(true);
            ok &= Check(SettingsViewModel.IsMetadataFieldEnabled(settings, "Description"), "select all turns them back on");

            var witcher = new Game("The Witcher 3: Wild Hunt");
            session.Database.Games.Add(witcher);
            model.SortingArticles = "The\nA\n";
            model.FillSortingNames();
            ok &= Check(session.Database.Games[witcher.Id].SortingName == "Witcher 03: Wild Hunt", $"sorting name filled ({session.Database.Games[witcher.Id].SortingName})");
            session.Database.Games.Remove(witcher.Id);
            model.Cancel();
            return ok;
        }

        /// <summary>Closes the launcher after a long enough session, not after a short one or while games run.</summary>
        private static bool ClientShutdownTest()
        {
            var library = new InstallableLibrary();
            var options = new AutoClientShutdownSettings { ShutdownClients = true, GraceTimeout = 0, MinimalSessionTime = 60, ShutdownPlugins = new System.Collections.Generic.List<Guid> { library.Id } };
            var running = 0;
            var shutdown = new Playnite.UI.Services.ClientShutdown(() => options, _ => library, () => running) { Delay = (_, _) => System.Threading.Tasks.Task.CompletedTask };
            var game = new Game("Shop game") { PluginId = library.Id };

            shutdown.GameStopped(game, 30).Wait();
            var ok = Check(library.ShutdownRequests == 0, "short session doesn't close the launcher");
            running = 1;
            shutdown.GameStopped(game, 600).Wait();
            ok &= Check(library.ShutdownRequests == 0, "launcher stays while another game runs");
            running = 0;
            shutdown.GameStopped(game, 600).Wait();
            ok &= Check(library.ShutdownRequests == 1, "launcher closed after the game");
            options.ShutdownClients = false;
            shutdown.GameStopped(game, 600).Wait();
            ok &= Check(library.ShutdownRequests == 1, "nothing closed when the option is off");
            return ok;
        }

        /// <summary>Changes settings the way fullscreen mode does, saves them, and checks they take effect.</summary>
        private static bool SettingsTest(PlayniteSession session, string neverDir)
        {
            var settings = session.AppSettings;
            var model = new NullShell().CreateSettings();
            ChoiceSetting Find(string title) => model.Items.First(a => a.Title == title);

            var afterLaunch = Find("After a game starts");
            afterLaunch.Selected = afterLaunch.Options.First(a => Equals(a.Value, AfterLaunchOptions.None));
            afterLaunch.Step(1);
            var ok = Check(settings.AfterLaunch == AfterLaunchOptions.Minimize, $"step changes AfterLaunch ({settings.AfterLaunch})");
            Find("Start in fullscreen mode").Step(1);
            ok &= Check(settings.StartInFullscreen != new PlayniteSettings().StartInFullscreen, "toggle flips StartInFullscreen");

            var proton = Find("Proton version");
            proton.Selected = proton.Options.First(a => (string)a.Value == "/fake/GE-Proton10-4");
            var runner = Find("Run Windows programs with");
            runner.Selected = runner.Options.First(a => Equals(a.Value, Playnite.Linux.WindowsRunner.Umu));
            ok &= Check(Playnite.Linux.WindowsCompat.ProtonPath == "/fake/GE-Proton10-4" && Playnite.Linux.WindowsCompat.Runner == Playnite.Linux.WindowsRunner.Umu,
                "runner and Proton choice apply to the launcher");

            // A library switched off is skipped by updates.
            Directory.CreateDirectory(neverDir);
            var fake = new FakeLibrary { NeverStartsDir = neverDir };
            var importer = new LibraryImporter(session.Database, new LocalLibraryPlugin[] { fake }, () => SDK.PlaytimeImportMode.NewImportsOnly)
            {
                IsEnabled = id => settings.Linux.IsLibraryEnabled(id)
            };
            settings.Linux.SetLibraryEnabled(FakeLibrary.FakeId, false);
            var skipped = importer.ImportAll();
            ok &= Check(skipped.Libraries.Count == 0 && skipped.Added == 0, "disabled library is skipped");
            settings.Linux.SetLibraryEnabled(FakeLibrary.FakeId, true);

            // Keep-out list: allow a removed game again.
            var exclusion = new ImportExclusionItem("sleeper", "Sleeper", FakeLibrary.FakeId, "Fake");
            session.Database.ImportExclusions.Add(exclusion);
            model = new NullShell().CreateSettings();
            ok &= Check(model.Exclusions.Any(a => a.Id == exclusion.Id), "kept-out game is listed");
            model.AllowAgain(model.Exclusions.First(a => a.Id == exclusion.Id));
            ok &= Check(session.Database.ImportExclusions[exclusion.Id] == null && !model.HasExclusions, "allow again removes the exclusion");

            model.SteamApiKey = "  ABC123  ";
            model.Save();
            var saved = File.ReadAllText(PlaynitePaths.ConfigFilePath);
            ok &= Check(saved.Contains("GE-Proton10-4") && saved.Contains("\"WindowsRunner\": 1") && saved.Contains("ABC123") && !saved.Contains("  ABC123"),
                "Linux settings saved to config.json");

            // Back to defaults so later runs of the harness start clean.
            settings.Linux = new Playnite.Linux.LinuxSettings();
            settings.Linux.Apply();
            settings.AfterLaunch = AfterLaunchOptions.Minimize;
            return ok;
        }

        /// <summary>Adds a game from a file, edits it, removes it.</summary>
        private static bool EditTest(PlayniteSession session, LibraryViewModel library, string coverFile)
        {
            var outDirForEdit = Path.GetDirectoryName(Path.GetDirectoryName(coverFile));
            var added = library.AddGameFromFile("/usr/bin/true");
            Pump(300);
            var ok = Check(library.SelectedGame?.Id == added.Id, "added game is selected");
            var editor = library.CreateEditor(added.Id);
            editor.Name = "Edited Name";
            editor.Actions[0].Arguments = "--flag";
            editor.Cover.SetFile(coverFile);
            editor.Genres.Add("Puzzle");
            editor.Genres.Add("Brand New Genre");
            editor.CompletionStatus.Add("Beaten");
            editor.CompletionStatus.Add("Playing");
            editor.ReleaseDate = "2008-4-29";
            editor.CriticScore = "88";
            editor.Playtime = "6";
            editor.AddLink();
            editor.Links[0].Name = "Store";
            editor.Links[0].Url = "https://example.com/store";
            editor.PreScript = "echo hi";
            editor.UseGlobalPreScript = false;
            editor.Roms.Add(new RomRow { Path = "/games/rom.iso" });
            ok &= Check(editor.PlaytimeText == "6 seconds", "time played under a minute reads like upstream");
            editor.UserScore = "101";
            ok &= Check(!editor.CanSave, "scores over 100 can't be saved");
            editor.UserScore = "";
            editor.ReleaseDate = "not a date";
            ok &= Check(!editor.CanSave && editor.ReleaseDateError, "a bad release date can't be saved");
            editor.ReleaseDate = "2008-4-29";

            var window = new EditGameWindow { DataContext = editor, Width = 900, Height = 740 };
            var tabs = window.FindControl<TabControl>("Tabs");
            foreach (var (index, name) in new[] { (0, "general"), (1, "advanced"), (2, "media"), (3, "links"), (4, "installation"), (5, "actions"), (6, "scripts") })
            {
                tabs.SelectedIndex = index;
                Snapshot(window, Path.Combine(outDirForEdit, $"edit-{name}.png"));
            }

            window.Close();
            editor.Save();
            Pump(300);
            var saved = session.Database.Games[added.Id];
            ok &= Check(saved.Name == "Edited Name" && saved.GameActions[0].Arguments == "--flag", "edit saved name and arguments");
            ok &= Check(saved.CoverImage != null && !Path.IsPathRooted(saved.CoverImage) && File.Exists(session.Database.GetFullFilePath(saved.CoverImage)),
                $"cover copied into library ({saved.CoverImage})");
            ok &= Check(saved.Genres.Select(a => a.Name).OrderBy(a => a).SequenceEqual(new[] { "Brand New Genre", "Puzzle" }), "genres saved, the new one created");
            ok &= Check(saved.CompletionStatus?.Name == "Playing", "a single field keeps only the last choice");
            ok &= Check(saved.ReleaseDate?.Year == 2008 && saved.CriticScore == 88 && saved.Playtime == 6, "date, score and play time saved");
            ok &= Check(saved.Links?.Count == 1 && saved.Links[0].Url == "https://example.com/store", "links saved");
            ok &= Check(saved.PreScript == "echo hi" && !saved.UseGlobalPreScript && saved.Roms?[0].Path == "/games/rom.iso", "scripts and ROMs saved");

            // Game scripts: the global one only when the game uses it; a failing pre-start script stops the start.
            session.AppSettings.PreScript = "echo global";
            ok &= Check(session.Launcher.GetScripts(saved, GameLauncher.ScriptStage.BeforeStart).SequenceEqual(new[] { "echo hi" }), "a game can skip the global script");
            saved.UseGlobalPreScript = true;
            ok &= Check(session.Launcher.GetScripts(saved, GameLauncher.ScriptStage.BeforeStart).SequenceEqual(new[] { "echo global", "echo hi" }), "global script runs first");
            session.AppSettings.PreScript = null;
            saved.PreScript = "exit 3";
            session.Database.Games.Update(saved);
            string failure = null;
            void OnFail(Game g, string message) => failure = message;
            session.Launcher.StartFailed += OnFail;
            session.Launcher.Play(saved);
            for (var i = 0; i < 50 && failure == null; i++)
            {
                Pump(100);
            }

            session.Launcher.StartFailed -= OnFail;
            ok &= Check(failure != null && failure.Contains("before starting") && !session.Database.Games[added.Id].IsRunning,
                $"a failing pre-start script stops the game ({failure})");

            var vm = library.Games.First(a => a.Id == added.Id);
            library.RemoveGame(vm, excludeFromImport: false);
            Pump(300);
            ok &= Check(session.Database.Games[added.Id] == null && library.Games.All(a => a.Id != added.Id), "removed game is gone");
            return ok;
        }

        /// <summary>The editor's Download Metadata… › source › Select Item › compare flow, with a fake source.</summary>
        private static bool MetadataPickTest(PlayniteSession session, LibraryViewModel library, string outDir)
        {
            var target = library.Games.First(a => a.Name == "Nebula Drift");
            target.EnsureCover();
            target.EnsureBackground();
            Pump(500);
            var shownCover = target.Cover;
            var shownBackground = target.Background;
            var editor = library.CreateEditor(target.Id);
            var oldGenres = string.Join(", ", editor.Genres.CheckedNames);
            editor.Description = "";
            editor.CriticScore = "";
            var coverBytes = File.ReadAllBytes(Path.Combine(outDir, "covers", "Hollow Lantern.png"));
            var updater = new Playnite.Metadata.MetadataUpdater(session.Database) { GetBytes = url => url.EndsWith(".png") ? coverBytes : null };
            var data = new Playnite.Metadata.FetchedMetadata
            {
                Name = "Nebula Drift: Remastered",
                Description = "From the source.",
                Genres = { "Space Sim" },
                CriticScore = 91,
                Platforms = { new Playnite.SDK.Models.MetadataSpecProperty("nintendo_switch") },
                Regions = { new Playnite.SDK.Models.MetadataSpecProperty("europe") },
                CoverUrls = { "https://images.example/missing.jpg", "https://images.example/cover.png" }
            };

            var prepare = editor.PrepareChanges(data, updater);
            for (var i = 0; i < 100 && !prepare.IsCompleted; i++)
            {
                Pump(50);
            }

            var changes = prepare.Result;
            var ok = Check(changes.Select(a => a.Title).SequenceEqual(new[] { "Name", "Description", "Platform", "Genres", "Region", "Critic Score", "Cover Image" }),
                $"each field the source has is offered ({string.Join(", ", changes.Select(a => a.Title))})");
            var conflicts = changes.Where(a => a.IsConflict).ToList();
            ok &= Check(conflicts.Select(a => a.Title).SequenceEqual(new[] { "Name", "Platform", "Genres", "Cover Image" }),
                $"only fields that already differ need a choice ({string.Join(", ", conflicts.Select(a => a.Title))})");
            ok &= Check(conflicts.Last().NewImage != null && conflicts.Last().CurrentImage != null, "a cover conflict shows both images");

            var compare = MetadataCompareDialog.Create("Test Source", conflicts);
            compare.Window.Width = 820;
            compare.Window.Height = 640;
            Snapshot(compare.Window, Path.Combine(outDir, "edit-metadata-compare.png"));
            compare.Window.Close();

            conflicts[0].UseCurrent = true; // keep the name
            editor.ApplyChanges(changes);
            ok &= Check(editor.Name == "Nebula Drift" && editor.Description == "From the source." && editor.CriticScore == "91",
                "kept fields stay; empty ones are filled");
            ok &= Check(editor.Genres.CheckedNames.SequenceEqual(new[] { "Space Sim" }) && oldGenres != "Space Sim", "a chosen list replaces the old values");
            ok &= Check(editor.Cover.IsChanged && editor.Regions.CheckedNames.SequenceEqual(new[] { "Europe" }), "new cover and region in the form");
            editor.Save();
            Pump(300);
            var saved = session.Database.Games[target.Id];
            ok &= Check(saved.Platforms?.Single().SpecificationId == "nintendo_switch" && saved.Regions?.Single().SpecificationId == "europe",
                "platform and region keep their ids when saved");
            ok &= Check(shownCover != null && target.Cover != null && !ReferenceEquals(target.Cover, shownCover),
                "the library shows a new cover right after saving, without a restart");
            ok &= Check(ReferenceEquals(target.Background, shownBackground), "an unchanged background isn't reloaded");

            var editBackground = library.CreateEditor(target.Id);
            editBackground.Background.SetFile(Path.Combine(outDir, "covers", "Pixel Harbor-bg.png"));
            editBackground.Save();
            Pump(800);
            ok &= Check(target.Background != null && !ReferenceEquals(target.Background, shownBackground),
                "the library shows a new background right after saving");

            var searched = new System.Collections.Generic.List<string>();
            var pick = SelectItemDialog.Create("Select Item - Test Source", "Nebula Drift", (query, token) =>
            {
                searched.Add(query);
                return new System.Collections.Generic.List<Playnite.Metadata.MetadataSearchResult>
                {
                    new() { Id = "1", Name = "Nebula Drift Arena", Year = 2019, Platforms = { "PC (Microsoft Windows)" } },
                    new() { Id = "2", Name = "Nebula Drift", Year = 2017, Platforms = { "PC (Microsoft Windows)", "Linux" }, Developers = { "Northwind" } }
                };
            }, token => "2");
            pick.Window.Width = 620;
            pick.Window.Height = 560;
            Snapshot(pick.Window, Path.Combine(outDir, "edit-select-item.png"));
            var list = pick.Window.GetVisualDescendants().OfType<ListBox>().First();
            ok &= Check(searched.SequenceEqual(new[] { "Nebula Drift" }), "the search starts with the game's name");
            ok &= Check((list.SelectedItem as Playnite.Metadata.MetadataSearchResult)?.Id == "2" && list.ItemCount == 2, "the current match is listed first and selected");
            pick.Window.Close();
            ok &= Check(pick.Result == null, "closing picks nothing");
            return ok;
        }

        /// <summary>Add Game › Manually…, Scan Automatically… and Flatpak Application…, with a fake application list.</summary>
        private static void WaitFor(Task task, int seconds = 10)
        {
            var watch = Stopwatch.StartNew();
            while (!task.IsCompleted && watch.Elapsed.TotalSeconds < seconds)
            {
                Pump(50);
            }
        }

        /// <summary>
        /// Emulators end to end, in a temporary home with stand-in emulators: the import wizard finds them,
        /// Configure Emulators sets up ES-DE's systems, Emulated Game scans and imports, and a game starts its emulator.
        /// </summary>
        private static bool EmulatorsTest(PlayniteSession session, LibraryViewModel library, string outDir)
        {
            var home = Path.Combine(Path.GetTempPath(), "playnite-snapshot-emu-" + Guid.NewGuid().ToString("N"));
            var bin = Path.Combine(home, "bin");
            var startedWith = Path.Combine(home, "started-with.txt");
            void File(string path, string text = "rom")
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                System.IO.File.WriteAllText(path, text);
            }

            void Script(string name, string body)
            {
                var path = Path.Combine(bin, name);
                File(path, "#!/bin/sh\n" + body);
                System.IO.File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            try
            {
                Script("azahar", $"printf '%s\\n' \"$@\" > '{startedWith}'\nsleep 1\n");
                Script("retroarch", "sleep 1\n");
                Script("Ryujinx", "sleep 1\n");
                foreach (var core in new[] { "snes9x", "mupen64plus_next", "gambatte" })
                {
                    File(Path.Combine(home, ".config", "retroarch", "cores", core + "_libretro.so"));
                }

                var esde = Path.Combine(home, "ES-DE");
                File(Path.Combine(esde, "settings", "es_settings.xml"), "<?xml version=\"1.0\"?>\n<string name=\"ROMDirectory\" value=\"\" />\n");
                File(Path.Combine(esde, "gamelists", "n3ds", "gamelist.xml"),
                    "<?xml version=\"1.0\"?>\n<alternativeEmulator>\n\t<label>Azahar (Standalone)</label>\n</alternativeEmulator>\n<gameList />\n");
                var roms = Path.Combine(home, "ROMs");
                File(Path.Combine(roms, "n3ds", "Lantern Quest (USA).cci"));
                File(Path.Combine(roms, "snes", "Pixel Knights (USA).zip"));
                File(Path.Combine(roms, "snes", "Pixel Knights II (Europe).zip"));
                File(Path.Combine(roms, "n64", "Sky Racer 64 (USA).z64"));
                File(Path.Combine(roms, "gb", "Tiny Tower (Japan).gb"));
                File(Path.Combine(roms, "switch", "Hollow Garden.nsp"));
                File(Path.Combine(roms, "ps3", "systeminfo.txt"));
                Directory.CreateDirectory(Path.Combine(esde, "downloaded_media", "snes", "covers"));
                System.IO.File.Copy(Path.Combine(outDir, "covers", "Iron Meadow.png"), Path.Combine(esde, "downloaded_media", "snes", "covers", "Pixel Knights (USA).png"));
                var env = new Playnite.Linux.EmulatorEnvironment
                {
                    Home = home,
                    FindInPath = name => System.IO.File.Exists(Path.Combine(bin, name)) ? Path.Combine(bin, name) : null
                };

                // Configure Emulators › Import: the Emulation Import Wizard
                var configure = new EmulatorsViewModel(session.Database, home);
                var wizard = new EmulatorImportViewModel(configure.IsAdded) { Environment = env };
                WaitFor(wizard.Detect());
                var ok = Check(wizard.Rows.Select(a => a.Name).SequenceEqual(new[] { "Azahar", "RetroArch", "Ryujinx" }) && wizard.Rows.All(a => a.Import),
                    $"the import wizard finds the installed emulators ({string.Join(", ", wizard.Rows.Select(a => a.Name))})");
                ok &= Check(wizard.Rows.Single(a => a.Name == "RetroArch").ProfilesText == "3 profiles", "RetroArch gets a profile per installed core");
                var wizardWindow = new EmulatorImportWindow { DataContext = wizard, Width = 1000, Height = 600 };
                Snapshot(wizardWindow, Path.Combine(outDir, "emulator-import.png"));
                wizardWindow.Close();

                configure.AddDetected(wizard.Checked());
                configure.SelectedEmulator = configure.Emulators.Single(a => a.Name == "RetroArch");
                configure.SelectedEmulator.SelectedProfile = configure.SelectedEmulator.Profiles.Single(a => a.Name == "Snes9x");
                var configureWindow = new EmulatorsWindow { DataContext = configure, Width = 1024, Height = 720 };
                Snapshot(configureWindow, Path.Combine(outDir, "configure-emulators.png"));

                ok &= Check(configure.AddEsDeConfigs() == 5, $"ES-DE's five system folders with games get scan configurations ({configure.StatusText})");
                configure.SelectedScanConfig = configure.ScanConfigs.Single(a => a.Name == "ES-DE: snes");
                ok &= Check(configure.SelectedScanConfig.SelectedProfile?.Name == "Snes9x"
                    && configure.ScanConfigs.Single(a => a.Name == "ES-DE: n3ds").SelectedEmulator?.Name == "Azahar",
                    "each system is scanned with ES-DE's emulator choice, else its default core");
                configureWindow.ShowScanConfigs();
                Snapshot(configureWindow, Path.Combine(outDir, "configure-emulators-scan.png"));
                configure.Save();
                configureWindow.Close();
                Pump(200);
                ok &= Check(session.Database.Emulators.Count == 3 && session.Database.GameScanners.Count == 5, "Save stores the emulators and scan configurations");

                // Add Game › Emulated Game…
                var emulated = new EmulatedGamesViewModel(library, home);
                ok &= Check(emulated.Scanners.Count == 1 && emulated.HasEsDe, "Emulated Game opens with one scan to set up");
                emulated.AddEsDeSystems();
                ok &= Check(emulated.Scanners.Count == 5 && emulated.Scanners.All(a => !a.Save), "ES-DE Systems replaces the blank setup, saved ones aren't saved again");
                emulated.Scanners[0].IsExpanded = true;
                var emulatedWindow = new EmulatedGamesWindow { DataContext = emulated, Width = 1000, Height = 720 };
                Snapshot(emulatedWindow, Path.Combine(outDir, "emulated-setup.png"));
                WaitFor(emulated.StartScan());
                ok &= Check(emulated.IsResults && emulated.Games.Count == 6,
                    $"Start Scan finds a game per ROM ({string.Join(", ", emulated.Games.Select(a => a.Name))}; {emulated.StatusText})");
                Snapshot(emulatedWindow, Path.Combine(outDir, "emulated-results.png"));
                emulated.Games.Single(a => a.Name == "Tiny Tower").Import = false;
                var added = emulated.Import();
                emulatedWindow.Close();
                Pump(300);
                ok &= Check(added.Count == 5, "Import adds the checked games");
                ok &= Check(emulated.Games.Single(a => a.Name == "Tiny Tower").PlatformText == "Nintendo Game Boy",
                    "an ES-DE system folder sets the platform, even when the core runs several");

                // The result menu: exclude a ROM the user doesn't want, in the saved scanner too.
                var rescan = new EmulatedGamesViewModel(library, home);
                rescan.AddEsDeSystems();
                WaitFor(rescan.StartScan());
                var tiny = rescan.Games.SingleOrDefault(a => a.Name == "Tiny Tower");
                ok &= Check(tiny != null && rescan.Games.Count == 1, $"a new scan finds only the game left out ({string.Join(", ", rescan.Games.Select(a => a.Name))})");
                var rescanWindow = new EmulatedGamesWindow { DataContext = rescan, Width = 1000, Height = 720 };
                rescanWindow.Show();
                Pump(200);
                var gameList = rescanWindow.FindControl<ListBox>("GameList");
                var tinyRow = gameList.GetVisualDescendants().OfType<ListBoxItem>().FirstOrDefault(a => a.DataContext == tiny);
                tinyRow?.RaiseEvent(new ContextRequestedEventArgs());
                Pump(200);
                ok &= Check(tinyRow != null && gameList.SelectedItem == tiny, "right-clicking a result selects it for the exclude menu");
                rescan.Exclude(new List<ScannedGameRow> { tiny }, folders: false);
                var gbScanner = session.Database.GameScanners.Single(a => a.Name == "ES-DE: gb");
                ok &= Check(rescan.Games.Count == 0 && gbScanner.ExcludedFiles?.SingleOrDefault() == "Tiny Tower (Japan).gb"
                    && rescan.StatusText.Contains("ES-DE: gb"), $"excluding a file takes it off the list and out of the saved scanner ({rescan.StatusText})");
                rescanWindow.Close();
                var third = new EmulatedGamesViewModel(library, home);
                third.AddEsDeSystems();
                WaitFor(third.StartScan());
                ok &= Check(third.Games.Count == 0, "later scans skip it");

                var quest = session.Database.Games.Single(a => a.Name == "Lantern Quest");
                var action = quest.GameActions.Single();
                ok &= Check(action.Type == GameActionType.Emulator && session.Database.Emulators[action.EmulatorId].Name == "Azahar"
                    && quest.Platforms.Single().SpecificationId == "nintendo_3ds" && quest.Regions.Single().Name == "USA" && quest.IsInstalled,
                    "an imported game plays with its emulator, with platform and region from the ROM");
                var knights = session.Database.Games.Single(a => a.Name == "Pixel Knights");
                ok &= Check(!knights.CoverImage.IsNullOrEmpty() && quest.CoverImage.IsNullOrEmpty(), "ES-DE's downloaded cover comes along");

                var editor = new EditGameWindow { DataContext = library.CreateEditor(quest.Id), Width = 900, Height = 740 };
                var tabs = editor.FindControl<TabControl>("Tabs");
                tabs.SelectedItem = tabs.Items.OfType<TabItem>().First(a => (a.Header as string) == "Actions");
                Snapshot(editor, Path.Combine(outDir, "edit-emulator-action.png"));
                editor.Close();

                var stopped = false;
                void onStopped(Game g, ulong s) => stopped |= g.Id == quest.Id;
                session.Launcher.GameStopped += onStopped;
                session.Launcher.StartFailed += (g, m) => { Console.WriteLine($"Start failed: {m}"); stopped = true; };
                session.Launcher.Play(quest);
                var watch = Stopwatch.StartNew();
                while (!stopped && watch.Elapsed.TotalSeconds < 15)
                {
                    Pump(100);
                }

                session.Launcher.GameStopped -= onStopped;
                var args = System.IO.File.Exists(startedWith) ? System.IO.File.ReadAllLines(startedWith) : new string[0];
                ok &= Check(args.SequenceEqual(new[] { Path.Combine(roms, "n3ds", "Lantern Quest (USA).cci") }),
                    $"Play starts the emulator with the ROM ({string.Join(" | ", args)})");

                File(Path.Combine(roms, "snes", "Pixel Knights III (USA).zip"));
                var updated = Playnite.Linux.EmulatedImport.UpdateAll(session.Database, CancellationToken.None, home: home);
                ok &= Check(updated.Select(a => a.Name).SequenceEqual(new[] { "Pixel Knights III" }),
                    $"Update Game Library adds the ROMs not imported yet, but not excluded ones ({string.Join(", ", updated.Select(a => a.Name))})");
                return ok;
            }
            finally
            {
                try
                {
                    Directory.Delete(home, true);
                }
                catch (IOException)
                {
                }
            }
        }

        private static bool AddGamesTest(PlayniteSession session, LibraryViewModel library, string outDir)
        {
            var blank = library.AddBlankGame();
            Pump(300);
            var ok = Check(session.Database.Games[blank.Id]?.Name == "New Game", "Manually… starts from a blank New Game");
            library.DiscardBlankGame(blank.Id);
            Pump(300);
            ok &= Check(session.Database.Games[blank.Id] == null, "cancelling the editor removes it again");

            var icon = Path.Combine(outDir, "covers", "Iron Meadow.png");
            var apps = new System.Collections.Generic.List<Playnite.Linux.FoundProgram>
            {
                new() { Name = "Star Racer", Path = "/usr/bin/flatpak", Arguments = "run org.example.StarRacer", Kind = Playnite.Linux.ProgramKind.Flatpak,
                        AppId = "org.example.StarRacer", Categories = { "Game" }, IconPath = icon },
                new() { Name = "Text Editor", Path = "/usr/bin/editor", Kind = Playnite.Linux.ProgramKind.Application, Categories = { "Utility" } },
                new() { Name = "Mahjong", Path = "/usr/games/mahjong", Kind = Playnite.Linux.ProgramKind.Application, Categories = { "Game", "BoardGame" } },
                new() { Name = "Sleepy", Path = "/bin/sleep", Arguments = "2", Kind = Playnite.Linux.ProgramKind.Application, Categories = { "Game" } }
            };
            var model = new AddGamesViewModel(library) { ApplicationSource = _ => apps };
            var detect = model.DetectInstalled();
            for (var i = 0; i < 40 && !detect.IsCompleted; i++)
            {
                Pump(50);
            }

            ok &= Check(model.Rows.Select(a => a.Name).SequenceEqual(new[] { "Star Racer", "Mahjong" }),
                $"Detect Installed lists games, hiding one already in the library ({string.Join(", ", model.Rows.Select(a => a.Name))})");
            model.GamesOnly = false;
            model.HideImported = false;
            ok &= Check(model.Rows.Count == 4 && model.Rows.Single(a => a.Name == "Sleepy").IsImported, "the filters can be turned off");
            model.GamesOnly = true;
            model.HideImported = true;
            ok &= Check(model.MarkAll == false && !model.HasChecked, "nothing is checked at first");
            model.Rows[0].Import = true;
            ok &= Check(model.MarkAll == null && model.HasChecked, "one checked row makes the header box partial");

            var window = new AddGamesWindow { DataContext = model, Width = 900, Height = 700 };
            Snapshot(window, Path.Combine(outDir, "add-games.png"));
            window.Close();

            var added = model.AddChecked();
            Pump(300);
            var game = session.Database.Games[added.Single().Id];
            ok &= Check(game.Name == "Star Racer" && game.IsInstalled && game.GameActions[0].Path == "/usr/bin/flatpak"
                && game.GameActions[0].Arguments == "run org.example.StarRacer", "Add Games adds the checked program as a playable game");
            ok &= Check(game.Source?.Name == "Flatpak" && game.Platforms?.Single().SpecificationId == "pc_linux" && !game.Icon.IsNullOrEmpty(),
                "a Flatpak game gets its source, platform and icon");

            var flatpak = new AddGamesViewModel(library) { ApplicationSource = _ => apps };
            var detectFlatpak = flatpak.DetectInstalled(flatpakOnly: true);
            for (var i = 0; i < 40 && !detectFlatpak.IsCompleted; i++)
            {
                Pump(50);
            }

            flatpak.HideImported = false;
            ok &= Check(flatpak.Rows.Select(a => a.Name).SequenceEqual(new[] { "Star Racer" }) && flatpak.Rows[0].IsImported && !flatpak.ShowGamesOnly,
                "Flatpak Application… lists only Flatpak apps, and knows which are added");

            var scanDir = Path.Combine(Path.GetTempPath(), "playnite-snapshot-scan-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(scanDir, "Cave Story"));
            File.WriteAllBytes(Path.Combine(scanDir, "Cave Story", "CaveStory.exe"), new byte[] { (byte)'M', (byte)'Z' });
            File.WriteAllBytes(Path.Combine(scanDir, "Cave Story", "unins000.exe"), new byte[] { (byte)'M', (byte)'Z' });
            var scan = new AddGamesViewModel(library);
            var scanning = scan.ScanFolder(scanDir);
            for (var i = 0; i < 40 && !scanning.IsCompleted; i++)
            {
                Pump(50);
            }

            ok &= Check(scan.Rows.Select(a => a.Name).SequenceEqual(new[] { "CaveStory" }) && !scan.ShowGamesOnly, "Scan Folder finds programs and skips uninstallers");
            Directory.Delete(scanDir, true);

            library.RemoveGame(library.Games.First(a => a.Id == game.Id), excludeFromImport: false);
            Pump(300);
            return ok;
        }

        /// <summary>--select &lt;name&gt;: the game shown in the real-library render.</summary>
        private static string RealImportSelect;

        private static int RealImport(PlayniteSession session, string outDir)
        {
            var result = session.Importer.ImportAll();
            Pump(500);
            Console.WriteLine(LibraryViewModel.FormatImportResult(result));
            var library = new LibraryViewModel(session.Library, session.Launcher, session.Importer);
            library.Sort = LibrarySort.LastPlayed;
            library.SelectedGame = RealImportSelect == null
                ? library.Games.FirstOrDefault()
                : library.Games.FirstOrDefault(a => a.Name.Contains(RealImportSelect, StringComparison.OrdinalIgnoreCase)) ?? library.Games.FirstOrDefault();
            Snapshot(new DesktopWindow { DataContext = new DesktopViewModel(library, new NullShell()), Width = 1400, Height = 860 }, Path.Combine(outDir, "real-desktop.png"));
            Snapshot(new FullscreenWindow { DataContext = new FullscreenViewModel(library, new NullShell()), Width = 1280, Height = 800 }, Path.Combine(outDir, "real-fullscreen.png"));
            session.Dispose();
            return 0;
        }

        private static void SeedLibrary(PlayniteSession session, string coverDir)
        {
            Directory.CreateDirectory(coverDir);
            var db = session.Database;
            var rnd = new Random(7);
            foreach (var demo in demoGames)
            {
                var platform = db.Platforms.Add(demo.platform);
                var game = new Game(demo.name)
                {
                    PlatformIds = new System.Collections.Generic.List<Guid> { platform.Id },
                    IsInstalled = demo.platform.StartsWith("PC") || rnd.Next(2) == 0,
                    Playtime = demo.hours * 3600 + (ulong)rnd.Next(3600),
                    LastActivity = demo.hours > 0 ? DateTime.Now.AddDays(-rnd.Next(60)) : null,
                    Added = DateTime.Now.AddDays(-rnd.Next(400)),
                    Description = $"<p><b>{demo.name}</b> is a demo entry generated by the snapshot harness.</p><p>Covers are rendered locally; no real game data is used.</p>",
                    CoverImage = RenderCover(Path.Combine(coverDir, $"{demo.name}.png"), demo.name, demo.a, demo.b, 300, 420),
                    BackgroundImage = RenderCover(Path.Combine(coverDir, $"{demo.name}-bg.png"), string.Empty, demo.b, demo.a, 1280, 720),
                    GenreIds = new System.Collections.Generic.List<Guid> { db.Genres.Add(genres[rnd.Next(genres.Length)]).Id, db.Genres.Add(genres[rnd.Next(genres.Length)]).Id }.Distinct().ToList(),
                    DeveloperIds = new System.Collections.Generic.List<Guid> { db.Companies.Add(studios[rnd.Next(studios.Length)]).Id },
                    PublisherIds = new System.Collections.Generic.List<Guid> { db.Companies.Add(studios[rnd.Next(studios.Length)]).Id },
                    FeatureIds = new System.Collections.Generic.List<Guid> { db.Features.Add("Single Player").Id },
                    ReleaseDate = new ReleaseDate(2005 + rnd.Next(20), 1 + rnd.Next(12), 1 + rnd.Next(28)),
                    Favorite = demo.hours > 40,
                    Links = new ObservableCollection<Link> { new Link("Website", "https://example.com/") }
                };
                db.Games.Add(game);
            }

            // A native "game" for the launch test: sleeps 2 s, tracked as a process.
            db.Games.Add(new Game("Launch Test")
            {
                IsInstalled = true,
                GameActions = new ObservableCollection<GameAction>
                {
                    new GameAction { Name = "Play", IsPlayAction = true, Type = GameActionType.File, Path = "/bin/sleep", Arguments = "2" }
                }
            });
        }

        private static string RenderCover(string path, string title, Color a, Color b, int w, int h)
        {
            var target = new RenderTargetBitmap(new PixelSize(w, h));
            using (var ctx = target.CreateDrawingContext())
            {
                var brush = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(a, 0), new GradientStop(b, 1) }
                };
                ctx.FillRectangle(brush, new Rect(0, 0, w, h));
                for (int i = 0; i < 6; i++)
                {
                    ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)), null,
                        new Point(w * (0.2 + 0.13 * i), h * (0.25 + 0.09 * (i % 3))), w * 0.18, w * 0.18);
                }

                if (!string.IsNullOrEmpty(title))
                {
                    var text = new FormattedText(title, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        new Typeface("Inter", FontStyle.Normal, FontWeight.Bold), 34, Brushes.White)
                    { MaxTextWidth = w - 40 };
                    ctx.DrawText(text, new Point(20, h - text.Height - 28));
                }
            }

            target.Save(path);
            return path;
        }

        private static void Pump(int ms)
        {
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < ms)
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(15);
            }
        }

        private static void Snapshot(Window window, string path)
        {
            window.Show();
            Pump(1500); // lets async cover loads and transitions finish
            using var frame = window.CaptureRenderedFrame();
            frame?.Save(path);
            Console.WriteLine($"Saved {path}");
        }

        private static bool FullscreenTest(FullscreenViewModel model, LibraryViewModel library, FullscreenWindow window, string outDir)
    {
        var ok = true;
        void Check(bool condition, string message)
        {
            if (!condition)
            {
                Console.WriteLine("FAIL fullscreen: " + message);
                ok = false;
            }
        }

        var first = library.SelectedGame;
        model.HandleInput(SDK.Events.ControllerInput.DPadDown);
        Check(library.Games.IndexOf(library.SelectedGame) == Math.Min(library.Games.Count - 1, library.Games.IndexOf(first) + model.Columns), "down moves a row");
        model.HandleInput(SDK.Events.ControllerInput.DPadUp);
        Check(library.SelectedGame == first, "up moves back");

        model.HandleInput(SDK.Events.ControllerInput.A);
        Check(model.IsDetailsOpen && model.IsPlayFocused, "A opens details, Play focused");
        Snapshot(window, Path.Combine(outDir, "fullscreen-details.png"));
        model.HandleInput(SDK.Events.ControllerInput.DPadRight);
        Check(model.IsOptionsFocused, "right focuses Game Options");
        model.HandleInput(SDK.Events.ControllerInput.A);
        Check(model.IsGameMenuOpen && !model.ListMenuItems.Any(a => a.Title == "Game details"), "A on Game Options opens the game menu");
        model.HandleInput(SDK.Events.ControllerInput.B);
        Check(model.IsDetailsOpen, "B goes back to details");
        model.HandleInput(SDK.Events.ControllerInput.RightShoulder);
        Check(library.SelectedGame != first && model.IsPlayFocused, "RB shows the next game");
        model.HandleInput(SDK.Events.ControllerInput.LeftShoulder);
        model.HandleInput(SDK.Events.ControllerInput.B);
        Check(model.IsGridActive && library.SelectedGame == first, "B closes details");
        model.HandleInput(SDK.Events.ControllerInput.Start);
        Check(model.IsGameMenuOpen && model.ListMenuItems.Any(a => a.Title == "Remove"), "Start opens the game menu");
        Snapshot(window, Path.Combine(outDir, "fullscreen-game-menu.png"));
        model.SelectedMenuItem = model.ListMenuItems.First(a => a.Title == "Remove");
        model.HandleInput(SDK.Events.ControllerInput.A);
        Check(model.IsGameMenuOpen && model.SelectedMenuItem?.Title == "Cancel", "Remove asks first, Cancel selected");
        var countBefore = library.Games.Count;
        model.HandleInput(SDK.Events.ControllerInput.A);
        Check(model.IsGridActive && library.Games.Count == countBefore, "Cancel keeps the game");

        model.HandleInput(SDK.Events.ControllerInput.Back);
        Check(model.IsMenuOpen, "Back (View) opens the main menu");
        Snapshot(window, Path.Combine(outDir, "fullscreen-menu.png"));
        model.HandleInput(SDK.Events.ControllerInput.B);
        Check(model.IsGridActive, "B closes the main menu");
        model.HandleInput(SDK.Events.ControllerInput.B);
        Check(model.IsGridActive, "B on the grid does nothing");

        model.HandleInput(SDK.Events.ControllerInput.RightShoulder);
        Check(model.SelectedPreset?.Name == "Favorites" && library.Games.All(a => a.IsFavorite), "RB switches to the Favorites preset");
        model.HandleInput(SDK.Events.ControllerInput.LeftShoulder);
        Check(model.SelectedPreset?.Name == "All", "LB goes back to All");

        model.HandleInput(SDK.Events.ControllerInput.RightStick);
        Check(model.IsFiltersOpen && model.SelectedFilterItem?.Label == "Clear", "right stick opens filters on Clear");
        model.HandleInput(SDK.Events.ControllerInput.DPadDown);
        model.HandleInput(SDK.Events.ControllerInput.A); // Installed
        Check(library.Filters.Installed && library.Games.All(a => a.IsInstalled), "Installed check box filters");
        model.HandleInput(SDK.Events.ControllerInput.DPadDown);
        model.HandleInput(SDK.Events.ControllerInput.DPadDown);
        model.HandleInput(SDK.Events.ControllerInput.DPadDown);
        model.HandleInput(SDK.Events.ControllerInput.DPadDown);
        model.HandleInput(SDK.Events.ControllerInput.DPadDown);
        Check(model.SelectedFilterItem?.Label == "Library", "Library row after the check boxes");
        model.HandleInput(SDK.Events.ControllerInput.DPadDown); // Platform
        model.HandleInput(SDK.Events.ControllerInput.A);
        Check(model.FilterTitle == "Platform" && model.FilterItems.All(a => a is CheckMenuItem), "A opens the platform list");
        model.HandleInput(SDK.Events.ControllerInput.A);
        var platformFilter = library.Filters.Groups.First(g => g.Title == "Platform");
        Check(platformFilter.IsActive, "checking a platform filters");
        Snapshot(window, Path.Combine(outDir, "fullscreen-filters-platform.png"));
        model.HandleInput(SDK.Events.ControllerInput.B);
        Check(model.IsFiltersOpen && model.SelectedFilterItem?.Label == "Platform", "B goes back to the sidebar");
        var sortRow = model.FilterItems.OfType<PickMenuItem>().First(a => a.Label == "Sort By");
        model.SelectedFilterItem = sortRow;
        model.HandleInput(SDK.Events.ControllerInput.A);
        Check(library.Sort != LibrarySort.Name && library.SortDescending, "Sort By changes the sort");
        model.HandleInput(SDK.Events.ControllerInput.DPadLeft);
        Check(library.Sort == LibrarySort.Name && !library.SortDescending, "and back to Name, ascending");
        model.SelectedFilterItem = model.FilterItems[0];
        model.HandleInput(SDK.Events.ControllerInput.A);
        Check(!library.Filters.Installed && !platformFilter.IsActive, "Clear clears filters");
        Snapshot(window, Path.Combine(outDir, "fullscreen-filters.png"));
        model.HandleInput(SDK.Events.ControllerInput.DPadRight);
        Check(model.IsGridActive && model.IsFilterPanelOpen, "right moves to the grid, sidebar stays open");
        var firstTile = library.SelectedGame;
        model.HandleInput(SDK.Events.ControllerInput.DPadRight);
        Check(library.SelectedGame != firstTile && model.IsGridActive, "right moves along the grid");
        Snapshot(window, Path.Combine(outDir, "fullscreen-filters-grid.png"));
        model.HandleInput(SDK.Events.ControllerInput.DPadLeft);
        Check(library.SelectedGame == firstTile && model.IsGridActive, "left moves back along the grid");
        model.HandleInput(SDK.Events.ControllerInput.DPadLeft);
        Check(model.IsFiltersOpen && model.SelectedFilterItem?.Label == "Clear", "left from the first column returns to the sidebar");
        model.HandleInput(SDK.Events.ControllerInput.B);
        Check(model.IsGridActive && !model.IsFilterPanelOpen, "B closes filters");

        model.HandleInput(SDK.Events.ControllerInput.LeftStick);
        Check(model.IsFiltersOpen && model.SelectedFilterItem?.Label == "Filter presets", "left stick opens filter presets");
        model.HandleInput(SDK.Events.ControllerInput.A);
        Pump(50);
        Check(model.SelectedPreset?.Name == "Favorites", "preset picker changes the preset");
        model.HandleInput(SDK.Events.ControllerInput.DPadLeft);
        Pump(50);
        model.HandleInput(SDK.Events.ControllerInput.RightStick);
        Check(model.IsGridActive && !model.IsFilterPanelOpen && model.SelectedPreset?.Name == "All", "right stick closes filters");

        model.HandleInput(SDK.Events.ControllerInput.Y);
        Check(model.IsSearchOpen, "Y opens search");
        model.Keyboard.Type("neb");
        Check(library.SearchText == "neb" && library.Games.Count == 1 && library.Games[0].Name == "Nebula Drift", "typing filters the grid");
        Snapshot(window, Path.Combine(outDir, "fullscreen-search.png"));
        model.HandleInput(SDK.Events.ControllerInput.X);
        Check(library.SearchText == "ne", "X deletes a letter");
        model.HandleInput(SDK.Events.ControllerInput.B);
        model.HandleInput(SDK.Events.ControllerInput.B);
        Check(library.SearchText.IsNullOrEmpty() && model.IsGridActive, "B clears an active search");

        model.OpenSettings();
        model.HandleInput(SDK.Events.ControllerInput.DPadDown);
        Snapshot(window, Path.Combine(outDir, "fullscreen-settings.png"));
        model.HandleInput(SDK.Events.ControllerInput.B);
        Check(model.IsGridActive, "B closes settings");

        var genreOption = library.Filters.Groups.First(g => g.Title == "Genre").Options.First();
        library.FilterBy("Genre", genreOption.Id);
        Check(library.Games.Count == genreOption.Count && library.Games.All(g => g.Game.GenreIds.Contains(genreOption.Id)), "a details link filters by its value");
        library.Filters.Clear();

        // Notifications: the bell shows how many, the main menu starts with them, A runs one, X / Y dismiss.
        {
            var notes = library.Notifications;
            notes.RemoveAll();
            Pump(50);
            var bell = window.FindControl<Avalonia.Controls.StackPanel>("NotificationsBell");
            Check(!bell.IsVisible, "no bell without notifications");
            model.HandleInput(SDK.Events.ControllerInput.Back);
            Check(model.IsMenuOpen && !model.ListMenuItems[0].Title.StartsWith("Notifications"), "no notifications entry when there are none");
            model.HandleInput(SDK.Events.ControllerInput.B);

            var revealed = false;
            notes.Add("fs-a", "Lantern Quest failed to start: the program wasn't found.", SDK.NotificationType.Error, () => revealed = true);
            notes.Add("fs-b", "Library update finished with 2 warnings.", SDK.NotificationType.Info);
            notes.Add("fs-c", "Steam: the Web API key was refused.", SDK.NotificationType.Error);
            Pump(100);
            Check(bell.IsVisible, "the bell shows when there are notifications");
            model.HandleInput(SDK.Events.ControllerInput.Back);
            Check(model.ListMenuItems[0].Title == "Notifications (3)", $"the main menu starts with them ({model.ListMenuItems[0].Title})");
            model.HandleInput(SDK.Events.ControllerInput.A);
            Check(model.IsNotificationsOpen && model.SelectedNotification?.Id == "fs-c", "A opens the panel, newest first");
            Pump(100);
            Snapshot(window, Path.Combine(outDir, "fullscreen-notifications.png"));
            model.HandleInput(SDK.Events.ControllerInput.X);
            Check(notes.Count == 2 && model.SelectedNotification?.Id == "fs-b", "X dismisses one, the next is selected");
            model.HandleInput(SDK.Events.ControllerInput.DPadDown);
            model.HandleInput(SDK.Events.ControllerInput.A);
            Check(revealed && model.IsGridActive && notes.Count == 1, "A runs its action, dismisses it and goes back to the games");
            model.OpenNotifications();
            model.HandleInput(SDK.Events.ControllerInput.Y);
            Check(notes.Count == 0 && model.SelectedNotification == null, "Y dismisses all");
            model.HandleInput(SDK.Events.ControllerInput.A);
            Check(model.IsNotificationsOpen, "A with nothing left does nothing");
            model.HandleInput(SDK.Events.ControllerInput.B);
            Check(model.IsGridActive, "B closes the panel");
        }

        if (ok)
        {
            Console.WriteLine("Fullscreen navigation: OK");
        }

        return ok;
    }

    private static bool LaunchTest(PlayniteSession session, LibraryViewModel library)
        {
            var game = session.Database.Games.First(a => a.Name == "Launch Test");
            var stopped = false;
            session.Launcher.GameStopped += (g, s) => stopped = true;
            session.Launcher.StartFailed += (g, m) => { Console.WriteLine($"Start failed: {m}"); stopped = true; };
            session.Launcher.Play(game);
            Pump(300);
            var running = session.Database.Games[game.Id].IsRunning;
            var watch = Stopwatch.StartNew();
            while (!stopped && watch.Elapsed.TotalSeconds < 15)
            {
                Pump(100);
            }

            var result = session.Database.Games[game.Id];
            Console.WriteLine($"Launch test: running-while-playing={running} stopped={stopped} playtime={result.Playtime}s playcount={result.PlayCount} isRunning={result.IsRunning}");
            return running && stopped && result.Playtime >= 1 && result.PlayCount == 1 && !result.IsRunning;
        }
    }
}
