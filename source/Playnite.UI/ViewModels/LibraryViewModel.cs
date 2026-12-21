using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Playnite.Libraries;
using Playnite.Linux;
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
    public enum LibrarySort
    {
        Name,
        LastPlayed,
        Playtime,
        RecentlyAdded
    }

    public static class LibrarySortNames
    {
        public static readonly Avalonia.Data.Converters.FuncValueConverter<LibrarySort, string> Converter = new(sort => sort switch
        {
            LibrarySort.LastPlayed => "Last played",
            LibrarySort.Playtime => "Time played",
            LibrarySort.RecentlyAdded => "Recently added",
            _ => "Name"
        });
    }

    /// <summary>Search, filter and sort over the library, shared by desktop and fullscreen modes.</summary>
    public partial class LibraryViewModel : ObservableObject
    {
        private readonly LibraryService library;
        private readonly GameLauncher launcher;
        private readonly LibraryImporter importer;
        private readonly GameInstaller installer;
        private Guid selectOnRefresh;

        public ObservableCollection<GameViewModel> Games { get; } = new();
        public IReadOnlyList<LibrarySort> SortOptions { get; } = Enum.GetValues<LibrarySort>();

        [ObservableProperty]
        private string searchText = string.Empty;

        [ObservableProperty]
        private bool installedOnly;

        [ObservableProperty]
        private LibrarySort sort = LibrarySort.Name;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(PlayCommand))]
        [NotifyCanExecuteChangedFor(nameof(CancelLaunchCommand))]
        [NotifyCanExecuteChangedFor(nameof(UninstallCommand))]
        private GameViewModel selectedGame;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(UpdateLibraryCommand))]
        private bool isUpdating;

        [ObservableProperty]
        private string statusMessage;

        public int TotalCount => library.Games.Count;
        public bool IsEmpty => library.Games.Count == 0;

        public LibraryViewModel(LibraryService library, GameLauncher launcher, LibraryImporter importer, GameInstaller installer = null)
        {
            this.library = library;
            this.launcher = launcher;
            this.importer = importer;
            this.installer = installer;
            if (installer != null)
            {
                installer.Finished += (game, installed) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    StatusMessage = installed ? $"{game.Name} is installed." : $"{game.Name} was uninstalled.");
                installer.Failed += (game, message) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    StatusMessage = $"Couldn't hand {game.Name} to its launcher: {message}");
            }

            library.LibraryChanged += (_, _) => Refresh();
            launcher.StartFailed += (game, message) => StatusMessage = $"Couldn't start {game.Name}: {message}";
            launcher.GameStopped += (game, seconds) => StatusMessage = $"{game.Name}: played {TimeSpan.FromSeconds(seconds):h\\:mm\\:ss}";
            Refresh();
        }

        partial void OnSearchTextChanged(string value) => Refresh();
        partial void OnInstalledOnlyChanged(bool value) => Refresh();
        partial void OnSortChanged(LibrarySort value) => Refresh();
        partial void OnSelectedGameChanged(GameViewModel value)
        {
            value?.EnsureBackground();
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

            IEnumerable<GameViewModel> query = library.Games;
            if (InstalledOnly)
            {
                query = query.Where(a => a.IsInstalled);
            }

            if (!SearchText.IsNullOrWhiteSpace())
            {
                query = query.Where(a => TextMatching.MatchTextFilter(SearchText, a.Name, true));
            }

            query = Sort switch
            {
                LibrarySort.LastPlayed => query.OrderByDescending(a => a.LastActivity ?? DateTime.MinValue),
                LibrarySort.Playtime => query.OrderByDescending(a => a.PlaytimeSeconds),
                LibrarySort.RecentlyAdded => query.OrderByDescending(a => a.Added ?? DateTime.MinValue),
                _ => query.OrderBy(a => a.SortingName, StringComparer.CurrentCultureIgnoreCase)
            };

            var selected = SelectedGame;
            var result = query.ToList();
            if (selectOnRefresh != Guid.Empty && result.FirstOrDefault(a => a.Id == selectOnRefresh) is GameViewModel pending)
            {
                selected = pending;
                selectOnRefresh = Guid.Empty;
            }

            if (result.SequenceEqual(Games))
            {
                SelectedGame = selected;
                return;
            }

            Games.Clear();
            foreach (var game in result)
            {
                Games.Add(game);
            }

            SelectedGame = selected != null && result.Contains(selected) ? selected : result.FirstOrDefault();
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
                var result = await Task.Run(() => importer.ImportAll());
                StatusMessage = FormatImportResult(result);
            }
            catch (Exception e)
            {
                StatusMessage = $"Library update failed: {e.Message}";
            }
            finally
            {
                IsUpdating = false;
            }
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
}
