using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Playnite.Linux;
using System;
using System.Collections.Generic;
using System.Linq;
using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace Playnite.UI.ViewModels
{
    /// <summary>A menu command the search window lists ("Library › Download Metadata…").</summary>
    public sealed record SearchCommand(string Group, string Name, Action Run)
    {
        public string Title => Group.IsNullOrEmpty() ? Name : $"{Group} › {Name}";
    }

    /// <summary>One row of the search window: a game or a command.</summary>
    public sealed class SearchResult
    {
        public string Title { get; init; }
        public string Subtitle { get; init; }
        public GameViewModel Game { get; init; }
        public SearchCommand Command { get; init; }
        public Bitmap Icon => Game?.Icon;
        public bool HasIcon => Icon != null;
        public bool IsCommand => Command != null;
        /// <summary>What Enter does ("Go to game", "Run").</summary>
        public string PrimaryText { get; init; }
        /// <summary>What Shift+Enter does ("Play", "Install"); null for commands.</summary>
        public string SecondaryText { get; init; }
    }

    /// <summary>
    /// Upstream's search window (Ctrl+F): games by name (fuzzy, initials work), menu commands, and with nothing typed
    /// the games played last. "#" searches only commands. Enter goes to the game, Shift+Enter plays (or installs) it,
    /// Ctrl+Enter edits it.
    /// </summary>
    public partial class SearchViewModel : ObservableObject
    {
        private readonly LibraryViewModel library;
        private readonly IReadOnlyList<SearchCommand> commands;
        private readonly Action<GameViewModel> goTo;
        private readonly Action<GameViewModel> play;
        private readonly Action<GameViewModel> edit;

        public SearchViewModel(LibraryViewModel library, IReadOnlyList<SearchCommand> commands,
            Action<GameViewModel> goTo, Action<GameViewModel> play, Action<GameViewModel> edit)
        {
            this.library = library;
            this.commands = commands ?? Array.Empty<SearchCommand>();
            this.goTo = goTo;
            this.play = play;
            this.edit = edit;
            Refresh();
        }

        [ObservableProperty]
        private string searchTerm = string.Empty;

        [ObservableProperty]
        private bool includeUninstalled = true;

        [ObservableProperty]
        private bool includeHidden;

        [ObservableProperty]
        private IReadOnlyList<SearchResult> results = Array.Empty<SearchResult>();

        [ObservableProperty]
        private SearchResult selectedResult;

        [ObservableProperty]
        private string heading;

        public bool HasNoResults => Results.Count == 0;

        partial void OnSearchTermChanged(string value) => Refresh();
        partial void OnIncludeUninstalledChanged(bool value) => Refresh();
        partial void OnIncludeHiddenChanged(bool value) => Refresh();
        partial void OnResultsChanged(IReadOnlyList<SearchResult> value) => OnPropertyChanged(nameof(HasNoResults));

        /// <summary>
        /// Add-ons' keyword searches: given what's typed, the search to run (heading, and the work, off the UI thread)
        /// when it starts with an add-on's keyword; null otherwise.
        /// </summary>
        public Func<string, (string Heading, Func<System.Threading.CancellationToken, List<SearchResult>> Run)?> KeywordSearch { get; init; }

        private System.Threading.CancellationTokenSource keywordCancel;

        public void Refresh()
        {
            var term = SearchTerm ?? string.Empty;
            keywordCancel?.Cancel();
            if (KeywordSearch?.Invoke(term) is { } keyword)
            {
                var cancel = keywordCancel = new System.Threading.CancellationTokenSource();
                Heading = keyword.Heading + " (searching…)";
                System.Threading.Tasks.Task.Run(() => keyword.Run(cancel.Token), cancel.Token).ContinueWith(task =>
                {
                    if (cancel.IsCancellationRequested)
                    {
                        return;
                    }

                    Heading = task.IsFaulted ? $"{keyword.Heading}: the search failed ({task.Exception?.InnerException?.Message})" : keyword.Heading;
                    Results = task.IsCompletedSuccessfully ? task.Result ?? new List<SearchResult>() : new List<SearchResult>();
                    SelectedResult = Results.FirstOrDefault();
                }, System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
                return;
            }

            var list = new List<SearchResult>();
            if (term.StartsWith("#"))
            {
                var commandTerm = term.Substring(1).Trim();
                list.AddRange(commands.Where(c => GameSearch.Matches(commandTerm, c.Name) || GameSearch.Matches(commandTerm, c.Title)).Select(CommandResult));
                Heading = "Commands";
            }
            else
            {
                var byId = library.AllGames.ToDictionary(g => g.Id);
                list.AddRange(GameSearch.Find(library.AllGames.Select(g => g.Game), term, IncludeHidden, IncludeUninstalled)
                    .Where(g => byId.ContainsKey(g.Id))
                    .Select(g => GameResult(byId[g.Id])));

                // Commands too (upstream's default), after the games and from two letters on, so they don't crowd games out.
                if (term.Trim().Length >= 2)
                {
                    list.AddRange(commands.Where(c => GameSearch.Matches(term.Trim(), c.Name)).Select(CommandResult));
                }
                Heading = term.IsNullOrWhiteSpace() ? "Recently played" : "Results";
            }

            Results = list;
            SelectedResult = list.FirstOrDefault();
        }

        private static SearchResult CommandResult(SearchCommand command) => new SearchResult
        {
            Title = command.Name,
            Subtitle = command.Group.IsNullOrEmpty() ? "Command" : $"Command · {command.Group}",
            Command = command,
            PrimaryText = "Run"
        };

        private static SearchResult GameResult(GameViewModel game)
        {
            var details = new[] { game.Platforms, game.Source, game.IsInstalled ? null : "Not installed", game.Game.Hidden ? "Hidden" : null }
                .Where(a => !a.IsNullOrWhiteSpace());
            return new SearchResult
            {
                Title = game.Name,
                Subtitle = string.Join(" · ", details),
                Game = game,
                PrimaryText = "Go to game",
                SecondaryText = game.IsInstalled ? "Play" : "Install"
            };
        }

        /// <summary>Up/Down in the search box.</summary>
        public void Move(int direction)
        {
            if (Results.Count == 0)
            {
                return;
            }

            var index = SelectedResult == null ? -1 : Results.ToList().IndexOf(SelectedResult);
            SelectedResult = Results[Math.Clamp(index + direction, 0, Results.Count - 1)];
        }

        /// <summary>Enter (primary), Shift+Enter (play/install) or Ctrl+Enter (edit) on the selected row; true closes the window.</summary>
        public bool Activate(bool secondary = false, bool editGame = false)
        {
            var result = SelectedResult;
            if (result == null)
            {
                return false;
            }

            if (result.Command != null)
            {
                result.Command.Run();
            }
            else if (editGame)
            {
                edit?.Invoke(result.Game);
            }
            else if (secondary)
            {
                play?.Invoke(result.Game);
            }
            else
            {
                goTo?.Invoke(result.Game);
            }

            return true;
        }
    }
}
