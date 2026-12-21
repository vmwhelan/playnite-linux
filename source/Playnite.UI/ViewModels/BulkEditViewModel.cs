using CommunityToolkit.Mvvm.ComponentModel;
using Playnite.Common;
using Playnite.Database;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace Playnite.UI.ViewModels
{
    /// <summary>A value in a bulk-edit list: checked when every game has it, partly checked when some do.</summary>
    public sealed partial class BulkPickItem : ObservableObject
    {
        public BulkPickItem(Guid id, string name, bool? state)
        {
            Id = id;
            Name = name;
            Initial = state;
            isChecked = state;
            IsThreeState = state == null;
        }

        public Guid Id { get; }
        public string Name { get; }
        public bool? Initial { get; }

        /// <summary>Values only some games have can go back to "some" (left as they are).</summary>
        public bool IsThreeState { get; }

        [ObservableProperty]
        private bool? isChecked;

        public bool IsChanged => IsChecked != Initial;
    }

    /// <summary>A database list field (genres, platforms...) edited for several games at once.</summary>
    public sealed partial class BulkPickerField : ObservableObject
    {
        private readonly Func<Game, List<Guid>> get;
        private readonly Action<Game, List<Guid>> set;
        private readonly Func<string, Guid> create;

        public BulkPickerField(string title, IEnumerable<DatabaseObject> all, IReadOnlyList<Game> games,
            Func<Game, List<Guid>> get, Action<Game, List<Guid>> set, Func<string, Guid> create)
        {
            Title = title;
            this.get = get;
            this.set = set;
            this.create = create;
            foreach (var item in all.Where(a => a != null).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var having = games.Count(g => get(g)?.Contains(item.Id) == true);
                Track(new BulkPickItem(item.Id, item.Name, having == 0 ? false : having == games.Count ? true : null));
            }
        }

        public string Title { get; }
        public ObservableCollection<BulkPickItem> Items { get; } = new();

        [ObservableProperty]
        private string search;

        public IEnumerable<BulkPickItem> Filtered => Search.IsNullOrWhiteSpace()
            ? Items
            : Items.Where(a => a.Name.Contains(Search.Trim(), StringComparison.CurrentCultureIgnoreCase));

        partial void OnSearchChanged(string value) => OnPropertyChanged(nameof(Filtered));

        /// <summary>"Action, RPG; some: Puzzle".</summary>
        public string Text
        {
            get
            {
                var all = string.Join(", ", Items.Where(a => a.IsChecked == true).Select(a => a.Name));
                var some = string.Join(", ", Items.Where(a => a.IsChecked == null).Select(a => a.Name));
                return some.Length == 0 ? all : all.Length == 0 ? $"some: {some}" : $"{all}; some: {some}";
            }
        }

        public bool IsChanged => Items.Any(a => a.IsChanged);

        private void Track(BulkPickItem item)
        {
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(BulkPickItem.IsChecked))
                {
                    OnPropertyChanged(nameof(Text));
                }
            };
            Items.Add(item);
        }

        /// <summary>A new value, given to every game.</summary>
        public void Add(string name)
        {
            name = name?.Trim();
            if (name.IsNullOrEmpty())
            {
                return;
            }

            var item = Items.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.CurrentCultureIgnoreCase));
            if (item == null)
            {
                item = new BulkPickItem(Guid.Empty, name, false);
                Track(item);
                OnPropertyChanged(nameof(Filtered));
            }

            item.IsChecked = true;
        }

        /// <summary>Adds the checked values and removes the unchecked ones; partly checked ones stay as each game has them.</summary>
        public void Apply(Game game)
        {
            if (!IsChanged)
            {
                return;
            }

            var ids = new List<Guid>(get(game) ?? new List<Guid>());
            foreach (var item in Items.Where(a => a.IsChanged))
            {
                if (item.IsChecked == false)
                {
                    ids.Remove(item.Id);
                }
                else if (item.IsChecked == true)
                {
                    var id = item.Id == Guid.Empty ? create(item.Name) : item.Id;
                    if (!ids.Contains(id))
                    {
                        ids.Add(id);
                    }
                }
            }

            set(game, ids.Count == 0 ? null : ids);
        }

        /// <summary>New values are created once, then given to every game.</summary>
        public void ResolveNew()
        {
            for (var i = 0; i < Items.Count; i++)
            {
                var item = Items[i];
                if (item.Id == Guid.Empty && item.IsChecked == true)
                {
                    var created = new BulkPickItem(create(item.Name), item.Name, false) { IsChecked = true };
                    Items[i] = created;
                }
            }
        }
    }

    /// <summary>A single-value field (source, completion status): keep each game's, clear it, or set one for all.</summary>
    public sealed partial class BulkChoiceField : ObservableObject
    {
        public static readonly DatabaseObject Keep = new DatabaseObject { Id = Guid.NewGuid(), Name = "(keep as is)" };
        public static readonly DatabaseObject None = new DatabaseObject { Id = Guid.Empty, Name = "None" };
        private readonly Action<Game, Guid> set;

        public BulkChoiceField(string title, IEnumerable<DatabaseObject> all, IReadOnlyList<Game> games, Func<Game, Guid> get, Action<Game, Guid> set)
        {
            Title = title;
            this.set = set;
            var common = games.Select(get).Distinct().ToList();
            Options = new[] { Keep, None }.Concat(all.Where(a => a != null).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)).ToList();
            selected = common.Count == 1 ? Options.Skip(1).FirstOrDefault(a => a.Id == common[0]) ?? Keep : Keep;
            initial = selected;
        }

        private readonly DatabaseObject initial;

        public string Title { get; }
        public List<DatabaseObject> Options { get; }

        [ObservableProperty]
        private DatabaseObject selected;

        public bool IsChanged => Selected != initial && Selected != Keep;

        public void Apply(Game game)
        {
            if (IsChanged)
            {
                set(game, Selected.Id);
            }
        }
    }

    /// <summary>A text field: the shared value, or empty with "Multiple values" when the games differ.</summary>
    public sealed partial class BulkTextField : ObservableObject
    {
        private readonly string initial;

        public BulkTextField(string title, IReadOnlyList<Game> games, Func<Game, string> get)
        {
            Title = title;
            var values = games.Select(get).Select(a => a ?? string.Empty).Distinct().ToList();
            IsMixed = values.Count > 1;
            initial = IsMixed ? string.Empty : values.FirstOrDefault() ?? string.Empty;
            value = initial;
        }

        public string Title { get; }
        public bool IsMixed { get; }
        public string Placeholder => IsMixed ? "Multiple values" : string.Empty;

        [ObservableProperty]
        private string value;

        public bool IsChanged => (Value ?? string.Empty) != initial;
    }

    /// <summary>A yes/no field; partly checked when the games differ.</summary>
    public sealed partial class BulkFlagField : ObservableObject
    {
        public BulkFlagField(string title, IReadOnlyList<Game> games, Func<Game, bool> get)
        {
            Title = title;
            var count = games.Count(get);
            Initial = count == 0 ? false : count == games.Count ? true : null;
            isChecked = Initial;
            IsThreeState = Initial == null;
        }

        public string Title { get; }
        public bool? Initial { get; }
        public bool IsThreeState { get; }

        [ObservableProperty]
        private bool? isChecked;

        public bool IsChanged => IsChecked != null && IsChecked != Initial;
    }

    /// <summary>
    /// Upstream's game editor with several games selected: a field changes only if you change it, and list
    /// fields add or remove values without touching the others.
    /// </summary>
    public partial class BulkEditViewModel : ObservableObject
    {
        private readonly GameDatabase database;
        private readonly List<Guid> gameIds;

        public BulkEditViewModel(IReadOnlyList<Game> selection, GameDatabase database)
        {
            this.database = database;
            gameIds = selection.Select(a => a.Id).ToList();
            var games = gameIds.Select(id => database.Games[id]).Where(a => a != null).ToList();
            Count = games.Count;

            Platforms = new BulkPickerField("Platform", database.Platforms, games, g => g.PlatformIds, (g, v) => g.PlatformIds = v, n => database.Platforms.Add(n).Id);
            Genres = new BulkPickerField("Genres", database.Genres, games, g => g.GenreIds, (g, v) => g.GenreIds = v, n => database.Genres.Add(n).Id);
            Developers = new BulkPickerField("Developers", database.Companies, games, g => g.DeveloperIds, (g, v) => g.DeveloperIds = v, n => database.Companies.Add(n).Id);
            Publishers = new BulkPickerField("Publishers", database.Companies, games, g => g.PublisherIds, (g, v) => g.PublisherIds = v, n => database.Companies.Add(n).Id);
            Categories = new BulkPickerField("Categories", database.Categories, games, g => g.CategoryIds, (g, v) => g.CategoryIds = v, n => database.Categories.Add(n).Id);
            Features = new BulkPickerField("Features", database.Features, games, g => g.FeatureIds, (g, v) => g.FeatureIds = v, n => database.Features.Add(n).Id);
            Tags = new BulkPickerField("Tags", database.Tags, games, g => g.TagIds, (g, v) => g.TagIds = v, n => database.Tags.Add(n).Id);
            Series = new BulkPickerField("Series", database.Series, games, g => g.SeriesIds, (g, v) => g.SeriesIds = v, n => database.Series.Add(n).Id);
            AgeRatings = new BulkPickerField("Age Rating", database.AgeRatings, games, g => g.AgeRatingIds, (g, v) => g.AgeRatingIds = v, n => database.AgeRatings.Add(n).Id);
            Regions = new BulkPickerField("Region", database.Regions, games, g => g.RegionIds, (g, v) => g.RegionIds = v, n => database.Regions.Add(n).Id);
            Source = new BulkChoiceField("Source", database.Sources, games, g => g.SourceId, (g, v) => g.SourceId = v);
            CompletionStatus = new BulkChoiceField("Completion Status", database.CompletionStatuses, games, g => g.CompletionStatusId, (g, v) => g.CompletionStatusId = v);
            ReleaseDate = new BulkTextField("Release Date", games, g => g.ReleaseDate?.Serialize());
            UserScore = new BulkTextField("User Score", games, g => g.UserScore?.ToString());
            CriticScore = new BulkTextField("Critic Score", games, g => g.CriticScore?.ToString());
            CommunityScore = new BulkTextField("Community Score", games, g => g.CommunityScore?.ToString());
            Description = new BulkTextField("Description", games, g => g.Description);
            Notes = new BulkTextField("Notes", games, g => g.Notes);
            Hidden = new BulkFlagField("Hidden", games, g => g.Hidden);
            Favorite = new BulkFlagField("Favorite", games, g => g.Favorite);
        }

        public int Count { get; }
        public string Title => $"Edit {Count} Games";

        public BulkPickerField Platforms { get; }
        public BulkPickerField Genres { get; }
        public BulkPickerField Developers { get; }
        public BulkPickerField Publishers { get; }
        public BulkPickerField Categories { get; }
        public BulkPickerField Features { get; }
        public BulkPickerField Tags { get; }
        public BulkPickerField Series { get; }
        public BulkPickerField AgeRatings { get; }
        public BulkPickerField Regions { get; }
        public BulkChoiceField Source { get; }
        public BulkChoiceField CompletionStatus { get; }
        public BulkTextField ReleaseDate { get; }
        public BulkTextField UserScore { get; }
        public BulkTextField CriticScore { get; }
        public BulkTextField CommunityScore { get; }
        public BulkTextField Description { get; }
        public BulkTextField Notes { get; }
        public BulkFlagField Hidden { get; }
        public BulkFlagField Favorite { get; }

        [ObservableProperty]
        private string statusText;

        private IEnumerable<BulkPickerField> Pickers => new[] { Platforms, Genres, Developers, Publishers, Categories, Features, Tags, Series, AgeRatings, Regions };

        private static bool TryScore(BulkTextField field, out int? score)
        {
            score = null;
            if (field.Value.IsNullOrWhiteSpace())
            {
                return true;
            }

            if (int.TryParse(field.Value.Trim(), out var value) && value >= 0 && value <= 100)
            {
                score = value;
                return true;
            }

            return false;
        }

        /// <summary>Writes the changed fields to every game; false (with a message) when a value isn't valid.</summary>
        public bool Save()
        {
            ReleaseDate? date = null;
            if (ReleaseDate.IsChanged && !ReleaseDate.Value.IsNullOrWhiteSpace())
            {
                if (!Playnite.SDK.Models.ReleaseDate.TryDeserialize(ReleaseDate.Value.Trim(), out var parsed))
                {
                    StatusText = "Release Date: use 2008-4-29, 2008-4 or 2008.";
                    return false;
                }

                date = parsed;
            }

            if (!TryScore(UserScore, out var user) || !TryScore(CriticScore, out var critic) || !TryScore(CommunityScore, out var community))
            {
                StatusText = "Scores are numbers from 0 to 100.";
                return false;
            }

            foreach (var picker in Pickers)
            {
                picker.ResolveNew();
            }

            using (database.BufferedUpdate())
            {
                foreach (var game in gameIds.Select(id => database.Games[id]).Where(a => a != null))
                {
                    foreach (var picker in Pickers)
                    {
                        picker.Apply(game);
                    }

                    Source.Apply(game);
                    CompletionStatus.Apply(game);
                    if (ReleaseDate.IsChanged)
                    {
                        game.ReleaseDate = date;
                    }

                    if (UserScore.IsChanged)
                    {
                        game.UserScore = user;
                    }

                    if (CriticScore.IsChanged)
                    {
                        game.CriticScore = critic;
                    }

                    if (CommunityScore.IsChanged)
                    {
                        game.CommunityScore = community;
                    }

                    if (Description.IsChanged)
                    {
                        game.Description = Description.Value.IsNullOrWhiteSpace() ? null : Description.Value;
                    }

                    if (Notes.IsChanged)
                    {
                        game.Notes = Notes.Value.IsNullOrWhiteSpace() ? null : Notes.Value;
                    }

                    if (Hidden.IsChanged)
                    {
                        game.Hidden = Hidden.IsChecked == true;
                    }

                    if (Favorite.IsChanged)
                    {
                        game.Favorite = Favorite.IsChecked == true;
                    }

                    database.Games.Update(game);
                }
            }

            return true;
        }
    }
}
