using CommunityToolkit.Mvvm.ComponentModel;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;

using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace Playnite.UI.ViewModels
{
    /// <summary>A count (or play time) and its share of a total, as in upstream's statistics.</summary>
    public sealed class StatItem
    {
        public StatItem(string name, ulong value, ulong total, string valueText = null, GameViewModel game = null)
        {
            Name = name;
            Value = value;
            Percentage = total == 0 ? 0 : (int)Math.Round(value * 100.0 / total);
            ValueText = valueText ?? value.ToString();
            Game = game;
        }

        public string Name { get; }
        public ulong Value { get; }
        public int Percentage { get; }
        public string PercentageText => $"{Percentage}%";
        public string ValueText { get; }
        public GameViewModel Game { get; }
    }

    /// <summary>Upstream's statistics for a set of games.</summary>
    public sealed class GameStats
    {
        public ulong TotalCount { get; init; }
        public StatItem Installed { get; init; }
        public StatItem NotInstalled { get; init; }
        public StatItem Hidden { get; init; }
        public StatItem Favorite { get; init; }
        public string TotalPlayTime { get; init; }
        public string AveragePlayTime { get; init; }
        public string TotalInstallSize { get; init; }
        public IReadOnlyList<StatItem> TopPlayed { get; init; }
        public IReadOnlyList<StatItem> CompletionStates { get; init; }
        public IReadOnlyList<StatItem> Libraries { get; init; }
        public bool HasTopPlayed => TopPlayed.Count > 0;
        public bool HasCompletionStates => CompletionStates.Count > 0;
    }

    /// <summary>
    /// Upstream's statistics view: overview, most played, completion status and libraries, for
    /// the whole library and for the games with one chosen value (a genre, a platform...).
    /// </summary>
    public partial class StatisticsViewModel : ObservableObject
    {
        public const int TopPlayedCount = 50;

        private readonly LibraryViewModel library;

        public StatisticsViewModel(LibraryViewModel library)
        {
            this.library = library;
            FilterFields = new LibraryFilters(library.Database, id => library.LibraryName(id));
        }

        [ObservableProperty]
        private bool includeHidden;

        [ObservableProperty]
        private GameStats globalStats;

        [ObservableProperty]
        private GameStats filteredStats;

        /// <summary>The fields the second section can be narrowed by, with their values.</summary>
        public LibraryFilters FilterFields { get; }

        [ObservableProperty]
        private FilterGroup selectedField;

        [ObservableProperty]
        private FilterOption selectedValue;

        partial void OnIncludeHiddenChanged(bool value) => Calculate();

        partial void OnSelectedFieldChanged(FilterGroup oldValue, FilterGroup newValue)
        {
            oldValue?.Clear();
            SelectedValue = null;
            Calculate();
        }

        partial void OnSelectedValueChanged(FilterOption value)
        {
            SelectedField?.Clear();
            if (value != null)
            {
                value.IsChecked = true;
            }

            Calculate();
        }

        public void Calculate()
        {
            var games = library.AllGames.Where(a => IncludeHidden || !a.IsHidden).ToList();
            FilterFields.Rebuild(games.Select(a => a.Game));
            if (SelectedValue != null && SelectedField?.Options.FirstOrDefault(a => a.Id == SelectedValue.Id) is FilterOption rebuilt && !rebuilt.IsChecked)
            {
                rebuilt.IsChecked = true;
            }

            GlobalStats = Compute(games);
            FilteredStats = Compute(SelectedField == null || SelectedValue == null
                ? games
                : games.Where(a => SelectedField.Matches(a.Game)).ToList());
        }

        private GameStats Compute(IReadOnlyList<GameViewModel> games)
        {
            var total = (ulong)games.Count;
            ulong Count(Func<GameViewModel, bool> predicate) => (ulong)games.Count(predicate);
            var playtime = games.Aggregate(0UL, (sum, a) => sum + a.PlaytimeSeconds);
            var played = Count(a => a.PlaytimeSeconds > 0);
            var installSize = games.Where(a => a.IsInstalled).Aggregate(0UL, (sum, a) => sum + (a.Game.InstallSize ?? 0));
            return new GameStats
            {
                TotalCount = total,
                Installed = new StatItem("Installed", Count(a => a.IsInstalled), total),
                NotInstalled = new StatItem("Uninstalled", Count(a => !a.IsInstalled), total),
                Hidden = new StatItem("Hidden", Count(a => a.IsHidden), total),
                Favorite = new StatItem("Favorite", Count(a => a.IsFavorite), total),
                TotalPlayTime = playtime == 0 ? "Not played" : GameViewModel.FormatPlaytime(playtime),
                AveragePlayTime = played == 0 ? "Not played" : GameViewModel.FormatPlaytime(playtime / played),
                TotalInstallSize = installSize == 0 ? "-" : GameViewModel.FormatSize(installSize),
                TopPlayed = games.Where(a => a.PlaytimeSeconds > 0)
                    .OrderByDescending(a => a.PlaytimeSeconds)
                    .Take(TopPlayedCount)
                    .Select(a => new StatItem(a.Name, a.PlaytimeSeconds, playtime, GameViewModel.FormatPlaytime(a.PlaytimeSeconds), a))
                    .ToList(),
                CompletionStates = games.Where(a => a.Game.CompletionStatus != null)
                    .GroupBy(a => a.Game.CompletionStatus.Name)
                    .Select(a => new StatItem(a.Key, (ulong)a.Count(), total))
                    .OrderByDescending(a => a.Value).ThenBy(a => a.Name)
                    .ToList(),
                Libraries = games.GroupBy(a => a.LibraryNameText)
                    .Select(a => new StatItem(a.Key.Length == 0 ? "Other" : a.Key, (ulong)a.Count(), total))
                    .OrderByDescending(a => a.Value).ThenBy(a => a.Name)
                    .ToList()
            };
        }

        /// <summary>Goes back to the library with this game selected.</summary>
        public void ShowGame(GameViewModel game) => library.Reveal(game);
    }
}
