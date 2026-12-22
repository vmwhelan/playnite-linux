using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Playnite.Libraries;
using Playnite.Linux;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.UI.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace Playnite.UI.ViewModels
{
    /// <summary>What the library is sorted by: upstream's sort fields (also the list view's columns).</summary>
    public enum LibrarySort
    {
        Name,
        LastPlayed,
        Playtime,
        RecentlyAdded,
        Platform,
        Library,
        Developer,
        Publisher,
        ReleaseDate,
        Genre,
        Category,
        Features,
        Tag,
        Installed,
        InstallFolder,
        InstallSize,
        RomPath,
        RecentActivity,
        PlayCount,
        CompletionStatus,
        Series,
        Version,
        AgeRating,
        Region,
        Source,
        Modified,
        UserScore,
        CriticScore,
        CommunityScore
    }

    public static class LibrarySortNames
    {
        public static readonly Avalonia.Data.Converters.FuncValueConverter<LibrarySort, string> Converter = new(Name);

        public static string Name(LibrarySort sort) => sort switch
        {
            LibrarySort.LastPlayed => "Last played",
            LibrarySort.Playtime => "Time played",
            LibrarySort.RecentlyAdded => "Date added",
            LibrarySort.ReleaseDate => "Release date",
            LibrarySort.InstallFolder => "Installation folder",
            LibrarySort.InstallSize => "Install size",
            LibrarySort.RomPath => "Image, ROM or ISO path",
            LibrarySort.RecentActivity => "Recent activity",
            LibrarySort.PlayCount => "Play count",
            LibrarySort.CompletionStatus => "Completion status",
            LibrarySort.AgeRating => "Age rating",
            LibrarySort.Modified => "Date modified",
            LibrarySort.UserScore => "User score",
            LibrarySort.CriticScore => "Critic score",
            LibrarySort.CommunityScore => "Community score",
            _ => sort.ToString()
        };

        /// <summary>Dates, counts and scores start with the largest; text starts at A.</summary>
        public static bool DescendingByDefault(LibrarySort sort) => sort is LibrarySort.LastPlayed or LibrarySort.Playtime
            or LibrarySort.RecentlyAdded or LibrarySort.RecentActivity or LibrarySort.PlayCount or LibrarySort.InstallSize
            or LibrarySort.Modified or LibrarySort.UserScore or LibrarySort.CriticScore or LibrarySort.CommunityScore;
    }

    /// <summary>Search, filter and sort over the library, shared by desktop and fullscreen modes.</summary>
    public partial class LibraryViewModel : ObservableObject
    {
        private readonly LibraryService library;
        private readonly GameLauncher launcher;
        private readonly LibraryImporter importer;
        private readonly GameInstaller installer;
        private System.Threading.CancellationTokenSource metadataCancel;

        /// <summary>Downloads metadata; null disables the feature (tests, no network).</summary>
        public Playnite.Metadata.MetadataUpdater Metadata { get; set; }

        /// <summary>Whether a library update should be followed by a metadata download for new games.</summary>
        public Func<bool> DownloadMetadataAfterUpdate { get; set; } = () => false;

        /// <summary>Runs (off the UI thread) after a library update adds games, before metadata.</summary>
        public Action<LibraryImportResult> AfterImport { get; set; }

        /// <summary>Pause between store requests; the Steam Store allows about 200 per 5 minutes.</summary>
        public TimeSpan MetadataRequestSpacing { get; set; } = TimeSpan.FromSeconds(1.5);
        private Guid selectOnRefresh;

        public ObservableCollection<GameViewModel> Games { get; } = new();

        /// <summary>Every game, whatever the search and filters.</summary>
        public IReadOnlyList<GameViewModel> AllGames => library.Games;

        public Playnite.Database.GameDatabase Database => library.Database;

        /// <summary>Selects a game, clearing the search and filters if they hide it.</summary>
        public void Reveal(GameViewModel game)
        {
            if (game == null)
            {
                return;
            }

            if (!Games.Contains(game))
            {
                SearchText = string.Empty;
                Filters.Clear();
                InstalledOnly = false;
            }

            if (!Games.Contains(game) && game.IsHidden)
            {
                Filters.Hidden = true;
            }

            SelectedGame = Games.FirstOrDefault(a => a.Id == game.Id);
        }

        /// <summary>What the desktop lists show: games, with group headers when grouped.</summary>
        public ObservableCollection<object> DisplayItems { get; } = new();

        /// <summary>
        /// (true, _) before <see cref="DisplayItems"/> changes, (false, keepScroll) after: keepScroll is false
        /// when the selected game was put back and the lists should scroll to it.
        /// </summary>
        public event Action<bool, bool> DisplayItemsUpdating;

        public GameGrouping Grouping { get; }
        public IReadOnlyList<GroupingOption> GroupingOptions => GameGrouping.Options;

        /// <summary>Upstream's "group by" (persisted by the desktop view).</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsGrouped), nameof(SelectedGrouping))]
        private GroupableField groupBy = GroupableField.None;

        public bool IsGrouped => GroupBy != GroupableField.None;

        public GroupingOption SelectedGrouping
        {
            get => GroupingOptions.FirstOrDefault(a => a.Field == GroupBy) ?? GroupingOptions[0];
            set => GroupBy = value?.Field ?? GroupableField.None;
        }

        private readonly HashSet<string> collapsedGroups = new();
        private Dictionary<string, GameGroupHeader> headers = new();
        public IReadOnlyList<LibrarySort> SortOptions { get; } = Enum.GetValues<LibrarySort>();

        [ObservableProperty]
        private string searchText = string.Empty;

        [ObservableProperty]
        private bool installedOnly;

        [ObservableProperty]
        private LibrarySort sort = LibrarySort.Name;

        /// <summary>Sort direction; picking a sort field sets its usual one (names A–Z, the rest newest/most first).</summary>
        [ObservableProperty]
        private bool sortDescending;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(PlayCommand))]
        [NotifyCanExecuteChangedFor(nameof(CancelLaunchCommand))]
        [NotifyCanExecuteChangedFor(nameof(UninstallCommand))]
        private GameViewModel selectedGame;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(UpdateLibraryCommand))]
        [NotifyCanExecuteChangedFor(nameof(UpdateEmulatedCommand))]
        [NotifyCanExecuteChangedFor(nameof(SyncEsDeCommand))]
        private bool isUpdating;

        [ObservableProperty]
        private string statusMessage;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(DownloadMetadataCommand))]
        private bool isDownloadingMetadata;

        public LibraryFilters Filters { get; }

        public int TotalCount => library.Games.Count;
        public bool IsEmpty => library.Games.Count == 0;

        /// <summary>The library has games but the search and filters hide all of them.</summary>
        public bool IsFilteredEmpty => !IsEmpty && Games.Count == 0;

        public bool HasNoVisibleGames => Games.Count == 0;

        /// <summary>Problems listed under the bell in the top panel.</summary>
        public Playnite.UI.Services.NotificationsService Notifications { get; } = new();

        /// <summary>Lists a library update's errors, replacing the previous update's ("Steam: …" per library).</summary>
        private void NotifyErrors(string prefix, IEnumerable<string> errors)
        {
            Notifications.RemoveWithPrefix(prefix);
            foreach (var error in errors)
            {
                var name = error.Split(':')[0];
                Notifications.Add(prefix + name, error, Playnite.SDK.NotificationType.Error);
            }
        }

        private Action RevealAction(Game game) => () =>
        {
            var model = library.Games.FirstOrDefault(a => a.Id == game.Id);
            if (model != null)
            {
                Reveal(model);
            }
        };

        public LibraryViewModel(LibraryService library, GameLauncher launcher, LibraryImporter importer, GameInstaller installer = null)
        {
            this.library = library;
            this.launcher = launcher;
            this.importer = importer;
            this.installer = installer;
            Filters = new LibraryFilters(library.Database, id => LibraryName(id));
            Grouping = new GameGrouping(library.Database, LibraryName);
            GameViewModel.LibraryNameLookup = id => id == Guid.Empty ? "Playnite" : LibraryName(id) ?? string.Empty;
            Filters.Changed += Refresh;
            if (installer != null)
            {
                installer.Finished += (game, installed) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    StatusMessage = installed ? $"{game.Name} is installed." : $"{game.Name} was uninstalled.");
                installer.Failed += (game, message) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    StatusMessage = $"Couldn't hand {game.Name} to its launcher: {message}";
                    Notifications.Add($"install:{game.Id}", StatusMessage, Playnite.SDK.NotificationType.Error, RevealAction(game));
                });
            }

            library.LibraryChanged += (_, _) => Refresh();
            launcher.StartFailed += (game, message) =>
            {
                StatusMessage = $"Couldn't start {game.Name}: {message}";
                Notifications.Add($"start:{game.Id}", StatusMessage, Playnite.SDK.NotificationType.Error, RevealAction(game));
            };
            launcher.GameStopped += (game, seconds) => StatusMessage = $"{game.Name}: played {TimeSpan.FromSeconds(seconds):h\\:mm\\:ss}";
            Refresh();
        }

        partial void OnSearchTextChanged(string value) => Refresh();
        partial void OnInstalledOnlyChanged(bool value) => Refresh();
        partial void OnSortChanged(LibrarySort value)
        {
            var descending = LibrarySortNames.DescendingByDefault(value);
            if (SortDescending != descending)
            {
                SortDescending = descending; // refreshes
            }
            else
            {
                Refresh();
            }
        }

        partial void OnSortDescendingChanged(bool value) => Refresh();

        /// <summary>A details link (genre, developer...): shows only games with that value, as upstream.</summary>
        public void FilterBy(string group, Guid id)
        {
            var option = Filters.Groups.FirstOrDefault(a => a.Title == group)?.Options.FirstOrDefault(a => a.Id == id);
            if (option == null)
            {
                return;
            }

            var selected = SelectedGame;
            Filters.Clear();
            option.IsChecked = true;
            if (selected != null && Games.Contains(selected))
            {
                SelectedGame = selected;
            }
        }

        partial void OnGroupByChanged(GroupableField value)
        {
            collapsedGroups.Clear();
            Refresh();
        }

        /// <summary>Names of upstream's libraries, for games from a library brought over from Windows.</summary>
        /// <summary>The name of the library a game was imported from (upstream's Library column).</summary>
        /// <summary>The launcher libraries (Open Client).</summary>
        public IReadOnlyList<Playnite.Libraries.LocalLibraryPlugin> Libraries => importer?.Libraries ?? (IReadOnlyList<Playnite.Libraries.LocalLibraryPlugin>)Array.Empty<Playnite.Libraries.LocalLibraryPlugin>();

        /// <summary>Tools menu: starts a software tool; a problem goes to the status bar and the notifications.</summary>
        public void StartSoftwareTool(Guid id)
        {
            var tool = library.Database.SoftwareApps[id];
            try
            {
                Playnite.Linux.SoftwareTools.Start(tool);
                StatusMessage = $"Started {tool.Name}.";
            }
            catch (Exception e)
            {
                StatusMessage = $"Couldn't start {tool?.Name}: {e.Message}";
                Notifications.Add($"tool:{id}", StatusMessage, Playnite.SDK.NotificationType.Error);
            }
        }

        public void OpenClient(Playnite.Libraries.LocalLibraryPlugin client)
        {
            try
            {
                client.OpenClient();
            }
            catch (Exception e)
            {
                StatusMessage = $"Couldn't open {client.Launcher}: {e.Message}";
            }
        }

        public string LibraryName(Guid id) => importer?.Libraries.FirstOrDefault(a => a.Id == id)?.Name ?? KnownLibraryName(id);

        private static string KnownLibraryName(Guid id)
        {
            var extension = BuiltinExtensions.GetExtensionFromId(id);
            return extension switch
            {
                BuiltinExtension.Unknown => null,
                BuiltinExtension.UplayLibrary => "Ubisoft Connect",
                BuiltinExtension.OriginLibrary => "EA app",
                BuiltinExtension.AmazonGamesLibrary => "Amazon",
                BuiltinExtension.ItchioLibrary => "itch.io",
                BuiltinExtension.PSNLibrary => "PlayStation",
                BuiltinExtension.BattleNetLibrary => "Battle.net",
                _ => extension.ToString().Replace("Library", string.Empty)
            };
        }

        public void ToggleGroup(GameGroupHeader header)
        {
            if (!collapsedGroups.Remove(header.Key))
            {
                collapsedGroups.Add(header.Key);
            }

            Refresh();
        }

        public void SetAllGroupsCollapsed(bool collapsed)
        {
            collapsedGroups.Clear();
            if (collapsed)
            {
                collapsedGroups.UnionWith(DisplayItems.OfType<GameGroupHeader>().Select(a => a.Key));
            }

            Refresh();
        }

        /// <summary>Builds the desktop list: the games, under group headers when grouped.</summary>
        private void UpdateDisplayItems(IReadOnlyList<GameViewModel> games)
        {
            var items = new List<object>();
            var newHeaders = new Dictionary<string, GameGroupHeader>();
            if (GroupBy == GroupableField.None)
            {
                items.AddRange(games);
            }
            else
            {
                var groups = games
                    .SelectMany(game => Grouping.GroupsOf(game.Game, GroupBy).Select(group => (group, game)))
                    .GroupBy(a => a.group.Key)
                    .Select(g => (group: g.First().group, games: g.Select(a => a.game).ToList()))
                    .OrderBy(a => PinIndex(a.group.Key))
                    .ThenBy(a => a.group.Order)
                    .ThenBy(a => a.group.Title, StringComparer.CurrentCultureIgnoreCase);
                foreach (var (group, members) in groups)
                {
                    var collapsed = collapsedGroups.Contains(group.Key);
                    var header = headers.TryGetValue(group.Key, out var old) && old.Count == members.Count && old.Title == group.Title
                        ? old
                        : new GameGroupHeader(group.Key, group.Title, members.Count, collapsed);
                    header.IsCollapsed = collapsed;
                    header.IsPinned = PinIndex(group.Key) != int.MaxValue;
                    newHeaders[group.Key] = header;
                    items.Add(header);
                    if (!collapsed)
                    {
                        items.AddRange(members);
                    }
                }
            }

            headers = newHeaders;
            if (items.SequenceEqual(DisplayItems))
            {
                return;
            }

            // Replace only the part that changed (a collapsed or expanded group is one run of rows), not the
            // whole list: rebuilding it makes the list lose its scroll position, and putting the selection back
            // scrolls to the selected game, so collapsing a group used to jump somewhere further down.
            var selected = SelectedGame;
            var start = 0;
            while (start < items.Count && start < DisplayItems.Count && ReferenceEquals(items[start], DisplayItems[start]))
            {
                start++;
            }

            var oldEnd = DisplayItems.Count;
            var newEnd = items.Count;
            while (oldEnd > start && newEnd > start && ReferenceEquals(items[newEnd - 1], DisplayItems[oldEnd - 1]))
            {
                oldEnd--;
                newEnd--;
            }

            DisplayItemsUpdating?.Invoke(true, true);
            var keepScroll = true;
            try
            {
                for (var i = oldEnd - 1; i >= start; i--)
                {
                    DisplayItems.RemoveAt(i);
                }

                for (var i = start; i < newEnd; i++)
                {
                    DisplayItems.Insert(i, items[i]);
                }

                // Lists drop the selection of a row that was taken out; put it back if the game is still listed.
                if (selected != null && SelectedGame != selected && items.Contains(selected))
                {
                    keepScroll = false;
                    SelectedGame = null;
                    SelectedGame = selected;
                }
            }
            finally
            {
                DisplayItemsUpdating?.Invoke(false, keepScroll);
            }
        }
        /// <summary>
        /// The selection is the one Refresh made (the top game), not one the user or code chose: it follows the
        /// top of the list while grouping, pins and filters settle (the grouping is restored after the first refresh).
        /// </summary>
        private bool autoSelected;
        private bool selectingTop;

        partial void OnSelectedGameChanged(GameViewModel value)
        {
            if (!selectingTop)
            {
                autoSelected = false;
            }

            value?.EnsureBackground();
            if (value != null && !SelectedGames.Contains(value))
            {
                // Selected from code (search, random game, after import): the selection is just that game.
                SelectedGames = new[] { value };
            }

            OnPropertyChanged(nameof(CanUninstallSelected));
            OnPropertyChanged(nameof(CanPlaySelected));
        }

        public void Refresh()
        {
            // Game state (launching, running) may have changed even if the list didn't.
            PlayCommand.NotifyCanExecuteChanged();
            CancelLaunchCommand.NotifyCanExecuteChanged();
            UninstallCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(CanUninstallSelected));
            OnPropertyChanged(nameof(CanPlaySelected));
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(TotalCount));

            // Count only games the Hidden filter lets through: hidden games show only with it on (and then only they do),
            // so counting them otherwise offers values that match nothing ("Macintosh (1)" for a hidden game).
            Filters.Rebuild(library.Games.Select(a => a.Game).Where(g => g.Hidden == Filters.Hidden));
            IEnumerable<GameViewModel> query = library.Games.Where(a => Filters.Matches(a.Game));
            if (InstalledOnly)
            {
                query = query.Where(a => a.IsInstalled);
            }

            if (!SearchText.IsNullOrWhiteSpace())
            {
                query = query.Where(a => TextMatching.MatchTextFilter(SearchText, a.Name, true));
            }

            var byName = StringComparer.CurrentCultureIgnoreCase;
            IOrderedEnumerable<GameViewModel> Order<TKey>(Func<GameViewModel, TKey> key) =>
                SortDescending ? query.OrderByDescending(key) : query.OrderBy(key);
            if (Sort == LibrarySort.Name)
            {
                query = SortDescending ? query.OrderByDescending(a => a.SortingName, byName) : query.OrderBy(a => a.SortingName, byName);
            }
            else if (GameViewModel.SortValue(Sort) is { } key)
            {
                // Games without the value go last either way, then by name.
                query = query.OrderBy(a => key(a) == null ? 1 : 0)
                    .ThenBy(key, SortDescending ? GameSortComparer.Descending : GameSortComparer.Ascending)
                    .ThenBy(a => a.SortingName, byName);
            }

            var selected = SelectedGame;
            var result = query.ToList();
            if (selectOnRefresh != Guid.Empty && result.FirstOrDefault(a => a.Id == selectOnRefresh) is GameViewModel pending)
            {
                selected = pending;
                selectOnRefresh = Guid.Empty;
            }

            var followTop = autoSelected && selected == SelectedGame;
            if (result.SequenceEqual(Games))
            {
                UpdateDisplayItems(result);
                if (followTop || selected == null)
                {
                    SelectTop(result);
                }
                else
                {
                    SelectedGame = selected;
                }

                return;
            }

            Games.Clear();
            foreach (var game in result)
            {
                Games.Add(game);
            }

            OnPropertyChanged(nameof(IsFilteredEmpty));
            OnPropertyChanged(nameof(HasNoVisibleGames));

            var keep = selected != null && result.Contains(selected) && !followTop;
            SelectedGame = keep ? selected : null;
            UpdateDisplayItems(result);
            if (!keep)
            {
                // The first game as the list shows it: grouped, pinned groups first. Not the first by sort order,
                // which can be anywhere once games are grouped.
                SelectTop(result);
            }
        }

        private void SelectTop(IReadOnlyList<GameViewModel> sorted)
        {
            selectingTop = true;
            try
            {
                SelectedGame = FirstListedGame(sorted);
                autoSelected = SelectedGame != null;
            }
            finally
            {
                selectingTop = false;
            }
        }

        /// <summary>The game at the top of the desktop list (in a collapsed group too); the first sorted game when not grouped.</summary>
        private GameViewModel FirstListedGame(IReadOnlyList<GameViewModel> sorted)
        {
            if (GroupBy == GroupableField.None)
            {
                return sorted.FirstOrDefault();
            }

            foreach (var item in DisplayItems)
            {
                if (item is GameViewModel game)
                {
                    return game;
                }

                // A collapsed group's first game, in sort order.
                if (item is GameGroupHeader header && header.IsCollapsed)
                {
                    var first = sorted.FirstOrDefault(g => Grouping.GroupsOf(g.Game, GroupBy).Any(a => a.Key == header.Key));
                    if (first != null)
                    {
                        return first;
                    }
                }
            }

            return sorted.FirstOrDefault();
        }

        /// <summary>The main action: play an installed game, or install one its launcher can install.</summary>
        private bool CanPlay() => SelectedGame != null && !SelectedGame.IsBusy &&
            (SelectedGame.IsInstalled || !SelectedGame.IsLibraryGame || installer?.CanInstall(SelectedGame.Game) == true);

        private bool CanUninstall() => CanUninstallGame(SelectedGame);

        public bool CanUninstallGame(GameViewModel game) => game != null && installer?.CanUninstall(game.Game) == true;

        public bool CanUninstallSelected => CanUninstall();

        public bool CanPlaySelected => CanPlay();

        /// <summary>Asks the game's launcher to uninstall it (the view confirms first).</summary>
        [RelayCommand(CanExecute = nameof(CanUninstall))]
        private void Uninstall()
        {
            installer.Uninstall(SelectedGame.Game);
            StatusMessage = $"Uninstalling {SelectedGame.Name}: confirm it in {SelectedGame.Source}.";
        }

        private bool CanCancelLaunch() => SelectedGame?.CanStopTracking == true;

        /// <summary>Stops waiting for or tracking the selected game; the game keeps running.</summary>
        [RelayCommand(CanExecute = nameof(CanCancelLaunch))]
        private void CancelLaunch()
        {
            if (installer?.IsWatching(SelectedGame.Id) == true)
            {
                installer.Cancel(SelectedGame.Id);
                StatusMessage = $"Stopped waiting for {SelectedGame.Name}.";
                return;
            }

            launcher.Cancel(SelectedGame.Id);
            StatusMessage = $"Stopped tracking {SelectedGame.Name}.";
        }

        private bool CanUpdateLibrary() => !IsUpdating && importer != null;

        /// <summary>Imports installed games from Steam and Lutris, and flags removed ones.</summary>
        [RelayCommand(CanExecute = nameof(CanUpdateLibrary))]
        private async Task UpdateLibrary()
        {
            IsUpdating = true;
            StatusMessage = "Updating library…";
            try
            {
                var result = await Task.Run(() =>
                {
                    var imported = importer.ImportAll();
                    if (imported.Added > 0)
                    {
                        AfterImport?.Invoke(imported);
                    }

                    return imported;
                });
                StatusMessage = FormatImportResult(result);
                Notifications.Remove("library-update");
                NotifyErrors("import:", result.Errors);
                if (result.Added > 0 && DownloadMetadataAfterUpdate() && !IsDownloadingMetadata)
                {
                    IsUpdating = false;
                    await DownloadMetadataFor(library.Games.Where(a => a.NeedsMetadata).ToList());
                }
            }
            catch (Exception e)
            {
                StatusMessage = $"Library update failed: {e.Message}";
                Notifications.Add("library-update", StatusMessage, Playnite.SDK.NotificationType.Error);
            }
            finally
            {
                IsUpdating = false;
            }
        }

        /// <summary>Update Game Library › Emulated Folders: scans the configurations included in bulk scans for new ROMs.</summary>
        [RelayCommand(CanExecute = nameof(CanUpdateLibrary))]
        private async Task UpdateEmulated()
        {
            IsUpdating = true;
            StatusMessage = "Scanning emulated folders…";
            try
            {
                var result = new LibraryImportResult();
                var errors = new List<string>();
                result.AddedGames.AddRange(await Task.Run(() => Playnite.Linux.EmulatedImport.UpdateAll(library.Database, System.Threading.CancellationToken.None, errors)));
                result.Libraries.Add("emulated folders");
                result.Errors.AddRange(errors);
                if (result.Added > 0)
                {
                    AfterImport?.Invoke(result);
                }

                StatusMessage = library.Database.GameScanners.Any(a => a.InGlobalUpdate)
                    ? FormatImportResult(result)
                    : "No scan configurations are included in bulk scans (Library › Configure Emulators › Auto-scan configurations).";
                Notifications.Remove("emulated-scan");
                NotifyErrors("emulated:", errors);
                if (result.Added > 0 && DownloadMetadataAfterUpdate() && !IsDownloadingMetadata)
                {
                    IsUpdating = false;
                    await DownloadMetadataFor(library.Games.Where(a => a.NeedsMetadata).ToList());
                }
            }
            catch (Exception e)
            {
                StatusMessage = $"Emulated folder scan failed: {e.Message}";
                Notifications.Add("emulated-scan", StatusMessage, Playnite.SDK.NotificationType.Error);
            }
            finally
            {
                IsUpdating = false;
            }
        }

        /// <summary>Library › Sync with ES-DE: its play time, flags, scraped info and collections for the games in its ROM folder.</summary>
        [RelayCommand(CanExecute = nameof(CanUpdateLibrary))]
        private async Task SyncEsDe()
        {
            var esDe = Playnite.Linux.EsDe.FindDataFolder();
            if (esDe == null)
            {
                StatusMessage = "ES-DE isn't set up (no ~/ES-DE folder).";
                return;
            }

            IsUpdating = true;
            StatusMessage = "Reading ES-DE's gamelists…";
            try
            {
                var roms = Playnite.Linux.EsDe.FindRomFolder(esDe);
                var changed = await Task.Run(() => Playnite.Linux.EsDe.Sync(library.Database, esDe, roms, library.Database.Games.ToList()));
                StatusMessage = changed == 0
                    ? "Everything ES-DE knows is in Playnite already."
                    : $"Updated {changed} game{(changed == 1 ? "" : "s")} from ES-DE.";
                Notifications.Remove("esde-sync");
            }
            catch (Exception e)
            {
                StatusMessage = $"ES-DE sync failed: {e.Message}";
                Notifications.Add("esde-sync", StatusMessage, Playnite.SDK.NotificationType.Error);
            }
            finally
            {
                IsUpdating = false;
            }
        }

        private bool CanDownloadMetadata() => Metadata != null && !IsDownloadingMetadata;

        /// <summary>Metadata for every game that has none yet.</summary>
        [RelayCommand(CanExecute = nameof(CanDownloadMetadata))]
        private Task DownloadMetadata() => DownloadMetadataFor(library.Games.Where(a => a.NeedsMetadata).ToList());

        public Task DownloadMetadataForGame(GameViewModel game) => game == null ? Task.CompletedTask : DownloadMetadataFor(new List<GameViewModel> { game });

        public void CancelMetadataDownload() => metadataCancel?.Cancel();

        /// <summary>"No games match": clears the search box, the filter panel and "installed only".</summary>
        [RelayCommand]
        public void ClearAllFilters()
        {
            SearchText = string.Empty;
            InstalledOnly = false;
            Filters.Clear();
        }

        /// <summary>The games a Download Metadata window choice covers.</summary>
        public IReadOnlyList<GameViewModel> GamesFor(MetadataGamesChoice choice) => choice switch
        {
            MetadataGamesChoice.Selected => SelectedGames.Count > 0 ? SelectedGames.ToList() : SelectedGame == null ? new List<GameViewModel>() : new List<GameViewModel> { SelectedGame },
            MetadataGamesChoice.Filtered => Games.ToList(),
            _ => AllGames.ToList()
        };

        /// <summary>Fills empty fields from the metadata sources in priority order (each next one for what's still empty), one game at a time.</summary>
        public async Task DownloadMetadataFor(IReadOnlyList<GameViewModel> games, Playnite.Metadata.MetadataDownloadOptions options = null)
        {
            if (Metadata == null || IsDownloadingMetadata)
            {
                return;
            }

            if (games.Count == 0)
            {
                StatusMessage = options == null ? "Every game already has metadata." : "No games to download metadata for.";
                return;
            }

            IsDownloadingMetadata = true;
            metadataCancel = new System.Threading.CancellationTokenSource();
            var token = metadataCancel.Token;
            int updated = 0, notFound = 0, failed = 0;
            var asked = new HashSet<string>();
            Playnite.Metadata.MetadataUpdater.MetadataReport lastReport = null;
            try
            {
                for (var i = 0; i < games.Count && !token.IsCancellationRequested; i++)
                {
                    var game = games[i];
                    StatusMessage = $"Downloading metadata {i + 1} of {games.Count}: {game.Name}";
                    try
                    {
                        var report = lastReport = new Playnite.Metadata.MetadataUpdater.MetadataReport();
                        var result = await Task.Run(() => Metadata.Update(game.Game, report, options, token));
                        asked.UnionWith(report.Asked);
                        if (result == Playnite.Metadata.MetadataResult.Updated)
                        {
                            updated++;
                        }
                        else if (result == Playnite.Metadata.MetadataResult.NotFound)
                        {
                            notFound++;
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception e)
                    {
                        failed++;
                        Playnite.SDK.LogManager.GetLogger().Warn($"Metadata download failed for {game.Name}: {e.Message}");
                        if (e is System.Net.Http.HttpRequestException { StatusCode: System.Net.HttpStatusCode.TooManyRequests })
                        {
                            StatusMessage = "The Steam Store asked to slow down; waiting a minute…";
                            await Task.Delay(TimeSpan.FromMinutes(1), token).ContinueWith(_ => { });
                        }
                    }

                    if (games.Count > 1 && i < games.Count - 1)
                    {
                        await Task.Delay(MetadataRequestSpacing, token).ContinueWith(_ => { });
                    }
                }
            }
            finally
            {
                IsDownloadingMetadata = false;
            }

            var parts = new List<string> { updated == 1 ? "1 game updated" : $"{updated} games updated" };
            if (notFound > 0)
            {
                parts.Add($"{notFound} not found in {JoinOr(asked)}");
            }

            if (failed > 0)
            {
                parts.Add($"{failed} failed (see the log)");
            }

            StatusMessage = $"Metadata{(token.IsCancellationRequested ? " (stopped)" : string.Empty)}: {string.Join(", ", parts)}.";
            if (failed > 0)
            {
                Notifications.Add("metadata", $"Metadata download failed for {(failed == 1 ? "1 game" : $"{failed} games")}; the log says why ({Playnite.PlaynitePaths.LogPath}).", Playnite.SDK.NotificationType.Error);
            }
            if (games.Count == 1 && lastReport != null && !token.IsCancellationRequested)
            {
                // One game (the game menu): say which sources had it.
                var name = games[0].Name;
                StatusMessage = lastReport.Asked.Count == 0
                    ? $"{name}: no metadata source is set up (Settings › Metadata)."
                    : lastReport.Filled.Count > 0
                        ? $"{name}: filled in from {string.Join(", then ", lastReport.Filled)}."
                        : lastReport.Found.Count > 0
                            ? $"{name}: found in {JoinOr(lastReport.Found)}, but it had nothing {(options?.Overwrite == true ? "new" : "for the empty fields")}."
                            : $"{name}: no match in {JoinOr(lastReport.Asked)}. Try Edit › Download Metadata… to search by hand.";
            }
        }

        private static string JoinOr(IEnumerable<string> names)
        {
            var list = names.Distinct().ToList();
            return list.Count switch
            {
                0 => "any source",
                1 => list[0],
                _ => string.Join(", ", list.Take(list.Count - 1)) + " or " + list[^1]
            };
        }

        public static string FormatImportResult(LibraryImportResult result)
        {
            if (result.Libraries.Count == 0 && result.Errors.Count == 0)
            {
                return "No Steam or Lutris installation found.";
            }

            var changes = new List<string>();
            if (result.Added > 0)
            {
                changes.Add(result.Added == 1 ? "1 new game" : $"{result.Added} new games");
            }

            if (result.Uninstalled > 0)
            {
                changes.Add($"{result.Uninstalled} no longer installed");
            }

            var text = result.Libraries.Count > 0
                ? $"Updated {string.Join(", ", result.Libraries)}: {(changes.Count == 0 ? "no changes" : string.Join(", ", changes))}."
                : string.Empty;
            if (result.Errors.Count > 0)
            {
                text = $"{text} Failed: {string.Join("; ", result.Errors)}".Trim();
            }

            return text;
        }

        /// <summary>Adds a game that runs the given program or script, and selects it once listed.</summary>
        public Game AddGameFromFile(string path)
        {
            var dir = Path.GetDirectoryName(path);
            var game = new Game(GuessName(path))
            {
                IsInstalled = true,
                InstallDirectory = dir,
                Added = DateTime.Now,
                GameActions = new ObservableCollection<GameAction>
                {
                    new GameAction { Name = "Play", IsPlayAction = true, Type = GameActionType.File, Path = path, WorkingDir = dir }
                }
            };

            var platformId = WindowsCompat.IsWindowsProgram(path) ? "pc_windows" : "pc_linux";
            var platform = library.Database.Platforms.Add(new List<MetadataProperty> { new MetadataSpecProperty(platformId) }).FirstOrDefault();
            if (platform != null)
            {
                game.PlatformIds = new List<Guid> { platform.Id };
            }

            selectOnRefresh = game.Id;
            library.Database.Games.Add(game);
            StatusMessage = $"Added {game.Name}.";
            return game;
        }

        /// <summary>Upstream's Add Game › Manually…: a blank "New Game" for the editor (removed again if the edit is cancelled).</summary>
        public Game AddBlankGame()
        {
            var game = new Game("New Game") { Added = DateTime.Now };
            selectOnRefresh = game.Id;
            library.Database.Games.Add(game);
            return game;
        }

        /// <summary>Removes a game added by <see cref="AddBlankGame"/> whose edit was cancelled.</summary>
        public void DiscardBlankGame(Guid id)
        {
            if (library.Database.Games[id] != null)
            {
                library.Database.Games.Remove(id);
            }
        }

        /// <summary>Games already added from a program: their play actions' program and arguments.</summary>
        public HashSet<string> ImportedProgramKeys() =>
            library.Database.Games
                .SelectMany(g => g.GameActions ?? new ObservableCollection<GameAction>())
                .Where(a => a.Type == GameActionType.File && !a.Path.IsNullOrWhiteSpace())
                .Select(a => ProgramKey(a.Path, a.Arguments))
                .ToHashSet(StringComparer.Ordinal);

        public static string ProgramKey(string path, string arguments) => $"{path}\n{arguments?.Trim()}";

        /// <summary>Upstream's "Add Games" in Select Games to Import: one installed game per program.</summary>
        public List<Game> AddPrograms(IEnumerable<FoundProgram> programs)
        {
            var db = library.Database;
            var added = new List<Game>();
            foreach (var program in programs)
            {
                var installDir = program.Kind == ProgramKind.File ? program.WorkDir : null;
                var game = new Game(program.Name)
                {
                    IsInstalled = true,
                    InstallDirectory = installDir,
                    Added = DateTime.Now,
                    GameActions = new ObservableCollection<GameAction>
                    {
                        new GameAction
                        {
                            Name = "Play",
                            IsPlayAction = true,
                            Type = GameActionType.File,
                            Path = program.Path,
                            Arguments = program.Arguments,
                            WorkingDir = program.WorkDir
                        }
                    }
                };

                var platformId = program.Kind == ProgramKind.File && WindowsCompat.IsWindowsProgram(program.Path) ? "pc_windows" : "pc_linux";
                var platform = db.Platforms.Add(new List<MetadataProperty> { new MetadataSpecProperty(platformId) }).FirstOrDefault();
                if (platform != null)
                {
                    game.PlatformIds = new List<Guid> { platform.Id };
                }

                if (program.Kind == ProgramKind.Flatpak)
                {
                    game.SourceId = db.Sources.Add("Flatpak").Id;
                }

                db.Games.Add(game);
                if (!program.IconPath.IsNullOrEmpty())
                {
                    try
                    {
                        game.Icon = db.AddFile(program.IconPath, game.Id, true, System.Threading.CancellationToken.None);
                        db.Games.Update(game);
                    }
                    catch (Exception e)
                    {
                        Playnite.SDK.LogManager.GetLogger().Warn($"Couldn't copy the icon of {program.Name}: {e.Message}");
                    }
                }

                added.Add(game);
            }

            SelectAfterImport(added);
            return added;
        }

        /// <summary>Selects the first added game once the list shows it, and says how many were added.</summary>
        public void SelectAfterImport(IReadOnlyList<Game> added)
        {
            if (added.Count > 0)
            {
                selectOnRefresh = added[0].Id;
                StatusMessage = added.Count == 1 ? $"Added {added[0].Name}." : $"Added {added.Count} games.";
            }
        }

        /// <summary>An editor for the game's current database state; null if it was removed.</summary>
        public EditGameViewModel CreateEditor(Guid gameId)
        {
            var game = library.Database.Games[gameId];
            if (game == null)
            {
                return null;
            }

            var libraryName = importer?.Libraries.FirstOrDefault(a => a.Id == game.PluginId)?.Name;
            return new EditGameViewModel(game, library.Database, libraryName);
        }

        /// <summary>"my_game-v1.2.x86_64" → "my game v1.2".</summary>
        public static string GuessName(string path)
        {
            var name = Path.GetFileName(path);
            foreach (var suffix in new[] { ".x86_64", ".x86", ".exe", ".sh", ".bin", ".AppImage", ".appimage", ".bat" })
            {
                if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    name = name[..^suffix.Length];
                }
            }

            name = name.Replace('_', ' ').Trim();
            return name.IsNullOrEmpty() ? Path.GetFileName(path) : name;
        }

        /// <summary>
        /// Removes a game and its media. For library games, <paramref name="excludeFromImport"/>
        /// keeps the next library update from adding it back.
        /// </summary>
        public void RemoveGame(GameViewModel game, bool excludeFromImport)
        {
            var db = library.Database;
            var dbGame = db.Games[game.Id];
            if (dbGame == null)
            {
                return;
            }

            if (dbGame.IsRunning || dbGame.IsLaunching)
            {
                launcher.Cancel(dbGame.Id);
            }

            db.Games.Remove(dbGame);
            if (excludeFromImport && dbGame.PluginId != Guid.Empty)
            {
                var libraryName = importer?.Libraries.FirstOrDefault(a => a.Id == dbGame.PluginId)?.Name;
                var exclusion = new ImportExclusionItem(dbGame.GameId, dbGame.Name, dbGame.PluginId, libraryName);
                if (db.ImportExclusions[exclusion.Id] == null)
                {
                    db.ImportExclusions.Add(exclusion);
                }
            }

            StatusMessage = $"Removed {dbGame.Name}.";
        }

        [RelayCommand(CanExecute = nameof(CanPlay))]
        private void Play()
        {
            StatusMessage = null;
            var game = SelectedGame?.Game;
            if (game != null && !game.IsInstalled && installer?.CanInstall(game) == true)
            {
                installer.Install(game);
                StatusMessage = $"Installing {game.Name}: finish it in {SelectedGame.Source}.";
                return;
            }

            launcher.Play(game);
        }

        /// <summary>Upstream's "Set Completion Status" (Guid.Empty clears it).</summary>
        public void SetCompletionStatus(GameViewModel game, Guid statusId) => UpdateGame(game, g => g.CompletionStatusId = statusId);

        /// <summary>Upstream's "Set Category…": the game's categories become exactly these.</summary>
        public void SetCategories(GameViewModel game, IEnumerable<Guid> categoryIds) =>
            UpdateGame(game, g => g.CategoryIds = categoryIds.Distinct().ToList() is { Count: > 0 } ids ? ids : null);

        /// <summary>Upstream's "Calculate install size": adds up the install folder.</summary>
        public async Task CalculateInstallSize(GameViewModel game)
        {
            var folder = game?.Game.InstallDirectory;
            StatusMessage = $"Calculating the install size of {game?.Name}…";
            var size = await Task.Run(() => Playnite.Linux.InstallSize.Calculate(folder));
            if (size == null)
            {
                StatusMessage = $"Couldn't find the install folder of {game?.Name}.";
                return;
            }

            UpdateGame(game, g => g.InstallSize = size);
            StatusMessage = $"{game.Name} takes {GameViewModel.FormatSize(size.Value)}.";
        }

        /// <summary>Upstream's "Create Desktop Shortcut": a launcher that plays the game through Playnite.</summary>
        public void CreateDesktopShortcut(GameViewModel game)
        {
            try
            {
                var icon = game.Game.Icon.IsNullOrEmpty() ? null : library.Database.GetFullFilePath(game.Game.Icon);
                var path = Playnite.Linux.DesktopShortcut.Create(game.Game, Playnite.Linux.DesktopShortcut.GetCommand(), icon);
                StatusMessage = $"Created {path}.";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                StatusMessage = $"Couldn't create the shortcut: {e.Message}";
            }
        }

        /// <summary>Marks or unmarks a game as favorite.</summary>
        public void SetFavorite(GameViewModel game, bool favorite) => UpdateGame(game, g => g.Favorite = favorite);

        /// <summary>Hides a game (it then only shows with the Hidden filter) or shows it again.</summary>
        public void SetHidden(GameViewModel game, bool hidden)
        {
            UpdateGame(game, g => g.Hidden = hidden);
            StatusMessage = hidden ? $"Hid {game.Name}. Check \"Hidden\" in the filter panel to see hidden games." : $"{game.Name} is visible again.";
        }

        /// <summary>Pinned groups by grouping field (Settings keeps them; tests use their own).</summary>
        public Func<Dictionary<string, List<string>>> PinnedGroupsStore { get; set; }

        /// <summary>Called after pins change, to save them right away (not only when Playnite exits).</summary>
        public Action PinsChanged { get; set; }

        private readonly Dictionary<string, List<string>> localPins = new();

        private List<string> Pins(bool create = false)
        {
            var store = PinnedGroupsStore?.Invoke() ?? localPins;
            var field = GroupBy.ToString();
            if (!store.TryGetValue(field, out var list) && create)
            {
                list = store[field] = new List<string>();
            }

            return list;
        }

        private int PinIndex(string key) => Pins()?.IndexOf(key) is int i && i >= 0 ? i : int.MaxValue;

        /// <summary>Pins a group to the top of this grouping (after groups pinned earlier), or unpins it.</summary>
        public void SetPinned(GameGroupHeader header, bool pinned)
        {
            var pins = Pins(create: true);
            pins.Remove(header.Key);
            if (pinned)
            {
                pins.Add(header.Key);
            }

            PinsChanged?.Invoke();
            Refresh();
        }

        /// <summary>Moves a pinned group up (-1) or down (+1) among the pinned ones.</summary>
        public void MovePinned(GameGroupHeader header, int direction)
        {
            var pins = Pins();
            var index = pins?.IndexOf(header.Key) ?? -1;
            var target = index + direction;
            if (index < 0 || target < 0 || target >= pins.Count)
            {
                return;
            }

            (pins[index], pins[target]) = (pins[target], pins[index]);
            PinsChanged?.Invoke();
            Refresh();
        }

        public bool CanMovePinned(GameGroupHeader header, int direction)
        {
            var pins = Pins();
            var index = pins?.IndexOf(header.Key) ?? -1;
            return index >= 0 && index + direction >= 0 && index + direction < pins.Count;
        }

        /// <summary>The games selected in the list (Ctrl/Shift-click); the focused one is <see cref="SelectedGame"/>.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasMultipleSelected))]
        private IReadOnlyList<GameViewModel> selectedGames = Array.Empty<GameViewModel>();

        public bool HasMultipleSelected => SelectedGames.Count > 1;

        /// <summary>The games a menu or shortcut acts on: the selection, or the focused game alone.</summary>
        public IReadOnlyList<GameViewModel> ActionGames(GameViewModel focused = null)
        {
            focused ??= SelectedGame;
            return SelectedGames.Count > 1 && (focused == null || SelectedGames.Contains(focused))
                ? SelectedGames
                : focused == null ? Array.Empty<GameViewModel>() : new[] { focused };
        }

        public void SetFavorite(IEnumerable<GameViewModel> games, bool favorite) => UpdateGames(games, g => g.Favorite = favorite);

        public void SetHidden(IEnumerable<GameViewModel> games, bool hidden)
        {
            var list = games.ToList();
            UpdateGames(list, g => g.Hidden = hidden);
            StatusMessage = hidden ? $"Hid {list.Count} games. Check \"Hidden\" in the filter panel to see hidden games." : $"{list.Count} games are visible again.";
        }

        public void SetCompletionStatus(IEnumerable<GameViewModel> games, Guid statusId) => UpdateGames(games, g => g.CompletionStatusId = statusId);

        /// <summary>Set Category… for several games: adds and removes categories, leaving the others as they are.</summary>
        public void ChangeCategories(IEnumerable<GameViewModel> games, IReadOnlyCollection<Guid> add, IReadOnlyCollection<Guid> remove) =>
            UpdateGames(games, g =>
            {
                var ids = (g.CategoryIds ?? new List<Guid>()).Except(remove).Concat(add).Distinct().ToList();
                g.CategoryIds = ids.Count > 0 ? ids : null;
            });

        public void RemoveGames(IEnumerable<GameViewModel> games, bool excludeFromImport)
        {
            var list = games.ToList();
            using (library.Database.BufferedUpdate())
            {
                foreach (var game in list)
                {
                    RemoveGame(game, excludeFromImport);
                }
            }

            StatusMessage = list.Count == 1 ? StatusMessage : $"Removed {list.Count} games.";
        }

        public void CreateDesktopShortcuts(IEnumerable<GameViewModel> games)
        {
            var list = games.ToList();
            foreach (var game in list)
            {
                CreateDesktopShortcut(game);
            }

            if (list.Count > 1)
            {
                StatusMessage = $"Created {list.Count} desktop shortcuts.";
            }
        }

        /// <summary>Upstream's Install Size › Calculate (all, or only games without a size).</summary>
        public async Task CalculateInstallSizes(IEnumerable<GameViewModel> games, bool onlyMissing)
        {
            var list = games.Where(g => g.Game.IsInstalled && !g.Game.InstallDirectory.IsNullOrEmpty() && (!onlyMissing || g.Game.InstallSize == null)).ToList();
            var done = 0;
            foreach (var game in list)
            {
                StatusMessage = $"Calculating install sizes: {++done} of {list.Count}…";
                var folder = game.Game.InstallDirectory;
                var size = await Task.Run(() => Playnite.Linux.InstallSize.Calculate(folder));
                if (size != null)
                {
                    UpdateGame(game, g => g.InstallSize = size);
                }
            }

            StatusMessage = list.Count == 0 ? "No installed games without an install size." : $"Calculated the install size of {list.Count} games.";
        }

        private void UpdateGames(IEnumerable<GameViewModel> games, Action<Game> change)
        {
            using (library.Database.BufferedUpdate())
            {
                foreach (var game in games.ToList())
                {
                    UpdateGame(game, change);
                }
            }
        }

        private void UpdateGame(GameViewModel game, Action<Game> change)
        {
            var dbGame = game == null ? null : library.Database.Games[game.Id];
            if (dbGame != null)
            {
                change(dbGame);
                library.Database.Games.Update(dbGame);
            }
        }

        /// <summary>Moves the selection by <paramref name="offset"/> items (controller/keyboard navigation).</summary>
        public void MoveSelection(int offset)
        {
            if (Games.Count == 0)
            {
                return;
            }

            var index = SelectedGame == null ? 0 : Games.IndexOf(SelectedGame) + offset;
            SelectedGame = Games[Math.Clamp(index, 0, Games.Count - 1)];
        }
    }

    /// <summary>Compares sort values: text by culture, ignoring case; numbers and dates as themselves.</summary>
    public sealed class GameSortComparer : IComparer<IComparable>
    {
        public static readonly GameSortComparer Ascending = new(false);
        public static readonly GameSortComparer Descending = new(true);
        private readonly bool descending;

        private GameSortComparer(bool descending) => this.descending = descending;

        public int Compare(IComparable x, IComparable y)
        {
            if (x == null || y == null)
            {
                return 0; // nulls are already ordered last
            }

            var result = x is string a && y is string b
                ? StringComparer.CurrentCultureIgnoreCase.Compare(a, b)
                : x.CompareTo(y);
            return descending ? -result : result;
        }
    }
}
