using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Playnite.Database;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace Playnite.UI.ViewModels
{
    public partial class FilterOption : ObservableObject
    {
        public Guid Id { get; }
        public string Name { get; }
        public int Count { get; }

        [ObservableProperty]
        private bool isChecked;

        public FilterOption(Guid id, string name, int count, bool isChecked)
        {
            Id = id;
            Name = name;
            Count = count;
            this.isChecked = isChecked;
        }
    }

    /// <summary>One list in the filter panel (platforms, genres...). Options are the values the library uses.</summary>
    public partial class FilterGroup : ObservableObject
    {
        private readonly Func<Game, IEnumerable<Guid>> selector;
        private readonly Func<Guid, string> nameOf;

        public static readonly Avalonia.Data.Converters.FuncValueConverter<bool, string> ChevronConverter = new(expanded => expanded ? "▾" : "▸");

        public string Title { get; }
        public ObservableCollection<FilterOption> Options { get; } = new();

        [ObservableProperty]
        private bool isExpanded = true;

        public bool HasOptions => Options.Count > 0;

        public event Action Changed;

        public FilterGroup(string title, Func<Game, IEnumerable<Guid>> selector, Func<Guid, string> nameOf)
        {
            Title = title;
            this.selector = selector;
            this.nameOf = nameOf;
        }

        public bool IsActive => Options.Any(a => a.IsChecked);

        /// <summary>
        /// A game passes when the group has nothing checked, or it has any checked value
        /// (all of them with upstream's "match all filters").
        /// </summary>
        public bool Matches(Game game, bool matchAll = false)
        {
            var selected = Options.Where(a => a.IsChecked).Select(a => a.Id).ToList();
            if (selected.Count == 0)
            {
                return true;
            }

            var values = (selector(game) ?? Enumerable.Empty<Guid>()).ToHashSet();
            return matchAll ? selected.All(values.Contains) : selected.Any(values.Contains);
        }

        public void Rebuild(IEnumerable<Game> games)
        {
            var checkedIds = Options.Where(a => a.IsChecked).Select(a => a.Id).ToHashSet();
            var counts = games
                .SelectMany(g => (selector(g) ?? Enumerable.Empty<Guid>()).Where(id => id != Guid.Empty).Distinct())
                .GroupBy(id => id)
                .Select(g => (id: g.Key, name: nameOf(g.Key), count: g.Count()))
                .Where(a => !a.name.IsNullOrWhiteSpace())
                .OrderBy(a => a.name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            if (counts.Select(a => (a.id, a.count)).SequenceEqual(Options.Select(a => (a.Id, a.Count))))
            {
                return;
            }

            foreach (var option in Options)
            {
                option.PropertyChanged -= OnOptionChanged;
            }

            Options.Clear();
            foreach (var (id, name, count) in counts)
            {
                var option = new FilterOption(id, name, count, checkedIds.Contains(id));
                option.PropertyChanged += OnOptionChanged;
                Options.Add(option);
            }

            OnPropertyChanged(nameof(HasOptions));
        }

        private void OnOptionChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            OnPropertyChanged(nameof(IsActive));
            Changed?.Invoke();
        }

        /// <summary>The checked ids, for a filter preset.</summary>
        public List<Guid> CheckedIds => Options.Where(a => a.IsChecked).Select(a => a.Id).ToList();

        /// <summary>Checks exactly these values (a filter preset); ids not in the library are ignored.</summary>
        public void Select(IEnumerable<Guid> ids)
        {
            var wanted = (ids ?? Enumerable.Empty<Guid>()).ToHashSet();
            foreach (var option in Options)
            {
                option.IsChecked = wanted.Contains(option.Id);
            }
        }

        public void Clear()
        {
            foreach (var option in Options.Where(a => a.IsChecked))
            {
                option.PropertyChanged -= OnOptionChanged;
                option.IsChecked = false;
                option.PropertyChanged += OnOptionChanged;
            }

            OnPropertyChanged(nameof(IsActive));
        }
    }

    /// <summary>
    /// Upstream's filter panel: state flags, then one list per field. Checked values in one
    /// list are alternatives (any); different lists must all match. Hidden games only show
    /// when "Hidden" is checked.
    /// </summary>
    public partial class LibraryFilters : ObservableObject
    {
        public IReadOnlyList<FilterGroup> Groups { get; }

        [ObservableProperty] private bool installed;
        [ObservableProperty] private bool notInstalled;
        [ObservableProperty] private bool favorites;
        [ObservableProperty] private bool hidden;

        /// <summary>Raised when any filter changes.</summary>
        public event Action Changed;

        /// <summary>The Library filter's entry for games run with an emulator that no library imported (emulated folders, ES-DE).</summary>
        public static readonly Guid EmulatedLibraryId = new Guid("e3a1a7d2-5b0c-4c8e-9a51-6f1d2c7b0e01");
        /// <summary>The Library filter's entry for other games no library imported (upstream's "Playnite": added by you).</summary>
        public static readonly Guid ManualLibraryId = new Guid("e3a1a7d2-5b0c-4c8e-9a51-6f1d2c7b0e02");

        /// <summary>Which library a game came from, for the Library filter; games added in Playnite are emulated or manual.</summary>
        public static Guid LibraryOf(Game game) =>
            game.PluginId != Guid.Empty ? game.PluginId
            : game.GameActions?.Any(a => a.Type == GameActionType.Emulator) == true ? EmulatedLibraryId
            : ManualLibraryId;

        public LibraryFilters(GameDatabase db, Func<Guid, string> libraryName = null)
        {
            static IEnumerable<Guid> One(Guid id) => id == Guid.Empty ? Enumerable.Empty<Guid>() : new[] { id };
            string LibraryTitle(Guid id) =>
                id == EmulatedLibraryId ? "Emulated"
                : id == ManualLibraryId ? "Added manually"
                : libraryName?.Invoke(id) ?? id.ToString();
            Groups = new List<FilterGroup>
            {
                // Upstream's two lists: the library that imported a game, and its store (Source).
                new("Library", g => new[] { LibraryOf(g) }, LibraryTitle),
                new("Source", g => One(g.SourceId), id => db.Sources[id]?.Name),
                new("Platform", g => g.PlatformIds, id => db.Platforms[id]?.Name),
                new("Genre", g => g.GenreIds, id => db.Genres[id]?.Name),
                new("Developer", g => g.DeveloperIds, id => db.Companies[id]?.Name),
                new("Publisher", g => g.PublisherIds, id => db.Companies[id]?.Name),
                new("Category", g => g.CategoryIds, id => db.Categories[id]?.Name),
                new("Features", g => g.FeatureIds, id => db.Features[id]?.Name),
                new("Tags", g => g.TagIds, id => db.Tags[id]?.Name),
                new("Completion", g => One(g.CompletionStatusId), id => db.CompletionStatuses[id]?.Name),
            };

            foreach (var group in Groups)
            {
                group.Changed += RaiseChanged;
            }
        }

        partial void OnInstalledChanged(bool value) => RaiseChanged();
        partial void OnNotInstalledChanged(bool value) => RaiseChanged();
        partial void OnFavoritesChanged(bool value) => RaiseChanged();
        partial void OnHiddenChanged(bool value) => RaiseChanged();

        /// <summary>Upstream's "match all filters": checked values in a list must all apply.</summary>
        [ObservableProperty]
        private bool matchAll;

        partial void OnMatchAllChanged(bool value) => RaiseChanged();

        public bool IsActive => Installed || NotInstalled || Favorites || Hidden || Groups.Any(a => a.IsActive);

        private bool suspend;

        private void RaiseChanged()
        {
            if (suspend)
            {
                return;
            }

            OnPropertyChanged(nameof(IsActive));
            Changed?.Invoke();
        }

        public bool Matches(Game game)
        {
            if (game.Hidden != Hidden)
            {
                return false;
            }

            // Both or neither checked: no install filter.
            if (Installed != NotInstalled && game.IsInstalled != Installed)
            {
                return false;
            }

            if (Favorites && !game.Favorite)
            {
                return false;
            }

            return Groups.All(a => a.Matches(game, MatchAll));
        }

        /// <summary>Refreshes the lists from the games in the library (keeps what's checked).</summary>
        public void Rebuild(IEnumerable<Game> games)
        {
            var list = games.ToList();
            foreach (var group in Groups)
            {
                group.Rebuild(list);
            }
        }

        /// <summary>Upstream's preset fields for each list here.</summary>
        private static readonly Dictionary<string, (Func<FilterPresetSettings, Playnite.SDK.Models.IdItemFilterItemProperties> Get, Action<FilterPresetSettings, Playnite.SDK.Models.IdItemFilterItemProperties> Set)> presetFields = new()
        {
            ["Library"] = (a => a.Library, (a, v) => a.Library = v),
            ["Source"] = (a => a.Source, (a, v) => a.Source = v),
            ["Platform"] = (a => a.Platform, (a, v) => a.Platform = v),
            ["Genre"] = (a => a.Genre, (a, v) => a.Genre = v),
            ["Developer"] = (a => a.Developer, (a, v) => a.Developer = v),
            ["Publisher"] = (a => a.Publisher, (a, v) => a.Publisher = v),
            ["Category"] = (a => a.Category, (a, v) => a.Category = v),
            ["Features"] = (a => a.Feature, (a, v) => a.Feature = v),
            ["Tags"] = (a => a.Tag, (a, v) => a.Tag = v),
            ["Completion"] = (a => a.CompletionStatuses, (a, v) => a.CompletionStatuses = v),
        };

        /// <summary>The filters as upstream stores them in a preset.</summary>
        public FilterPresetSettings ToPresetSettings(string searchText)
        {
            var settings = new FilterPresetSettings
            {
                UseAndFilteringStyle = MatchAll,
                IsInstalled = Installed,
                IsUnInstalled = NotInstalled,
                Favorite = Favorites,
                Hidden = Hidden,
                Name = searchText.IsNullOrWhiteSpace() ? null : searchText
            };

            foreach (var group in Groups)
            {
                var ids = group.CheckedIds;
                if (ids.Count > 0 && presetFields.TryGetValue(group.Title, out var field))
                {
                    field.Set(settings, new Playnite.SDK.Models.IdItemFilterItemProperties { Ids = ids });
                }
            }

            return settings;
        }

        /// <summary>Applies a preset's filters (one refresh). Filters this panel doesn't have yet are ignored.</summary>
        public void Apply(FilterPresetSettings settings)
        {
            settings ??= new FilterPresetSettings();
            suspend = true;
            MatchAll = settings.UseAndFilteringStyle;
            Installed = settings.IsInstalled;
            NotInstalled = settings.IsUnInstalled;
            Favorites = settings.Favorite;
            Hidden = settings.Hidden;
            foreach (var group in Groups)
            {
                group.Select(presetFields.TryGetValue(group.Title, out var field) ? field.Get(settings)?.Ids : null);
            }

            suspend = false;
            RaiseChanged();
        }

        [RelayCommand]
        public void Clear()
        {
            suspend = true;
            Installed = NotInstalled = Favorites = Hidden = false;
            foreach (var group in Groups)
            {
                group.Clear();
            }

            suspend = false;
            RaiseChanged();
        }
    }
}
