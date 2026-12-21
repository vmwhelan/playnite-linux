using CommunityToolkit.Mvvm.ComponentModel;
using Playnite.Common;
using Playnite.Database;
using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace Playnite.UI.ViewModels
{
    /// <summary>A value in the Library Manager: its name and how many games use it.</summary>
    public sealed class ManagerItem
    {
        public ManagerItem(Guid id, string name, int count)
        {
            Id = id;
            Name = name;
            Count = count;
        }

        public Guid Id { get; }
        public string Name { get; }
        public int Count { get; }
        public string CountText => Count == 1 ? "1 game" : $"{Count} games";
    }

    /// <summary>
    /// One tab of the Library Manager (genres, companies...): add, rename, merge and remove values.
    /// Changes go straight to the database; removing or merging also updates the games using them.
    /// </summary>
    public sealed partial class ManagerField : ObservableObject
    {
        private readonly GameDatabase database;
        private readonly Func<IEnumerable<DatabaseObject>> all;
        private readonly Func<string, DatabaseObject> add;
        private readonly Func<Guid, DatabaseObject> get;
        private readonly Action<DatabaseObject> update;
        private readonly Action<Guid> remove;
        private readonly Func<Game, IEnumerable<Guid>> used;
        private readonly Func<Game, Func<Guid, Guid?>, bool> remap;

        /// <summary>Extra uses outside games (emulator profiles for platforms), so they aren't removed as unused.</summary>
        public Func<IEnumerable<Guid>> OtherUses { get; set; }

        /// <summary>Re-points uses outside games (emulator profiles, scanners) when merging or removing.</summary>
        public Action<Func<Guid, Guid?>> RemapOther { get; set; }

        public ManagerField(string title, GameDatabase database, Func<IEnumerable<DatabaseObject>> all, Func<string, DatabaseObject> add,
            Func<Guid, DatabaseObject> get, Action<DatabaseObject> update, Action<Guid> remove,
            Func<Game, IEnumerable<Guid>> used, Func<Game, Func<Guid, Guid?>, bool> remap)
        {
            Title = title;
            this.database = database;
            this.all = all;
            this.add = add;
            this.get = get;
            this.update = update;
            this.remove = remove;
            this.used = used;
            this.remap = remap;
        }

        public string Title { get; }
        public ObservableCollection<ManagerItem> Items { get; } = new();

        [ObservableProperty]
        private string search;

        partial void OnSearchChanged(string value) => Refresh();

        public void Refresh()
        {
            var counts = new Dictionary<Guid, int>();
            foreach (var game in database.Games)
            {
                foreach (var id in (used(game) ?? Enumerable.Empty<Guid>()).Where(a => a != Guid.Empty).Distinct())
                {
                    counts[id] = counts.TryGetValue(id, out var count) ? count + 1 : 1;
                }
            }

            Items.Clear();
            foreach (var item in all().Where(a => a != null)
                .Where(a => Search.IsNullOrWhiteSpace() || (a.Name ?? string.Empty).Contains(Search.Trim(), StringComparison.CurrentCultureIgnoreCase))
                .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                Items.Add(new ManagerItem(item.Id, item.Name, counts.TryGetValue(item.Id, out var count) ? count : 0));
            }
        }

        public ManagerItem FindByName(string name, Guid except = default) => all()
            .Where(a => a != null && a.Id != except && string.Equals(a.Name, name?.Trim(), StringComparison.CurrentCultureIgnoreCase))
            .Select(a => new ManagerItem(a.Id, a.Name, 0)).FirstOrDefault();

        /// <summary>Adds a value; false if one with that name exists.</summary>
        public bool Add(string name)
        {
            name = name?.Trim();
            if (name.IsNullOrEmpty() || FindByName(name) != null)
            {
                return false;
            }

            add(name);
            Refresh();
            return true;
        }

        /// <summary>Renames a value; false if another value has that name (merge instead).</summary>
        public bool Rename(ManagerItem item, string name)
        {
            name = name?.Trim();
            var target = item == null ? null : get(item.Id);
            if (target == null || name.IsNullOrEmpty() || FindByName(name, item.Id) != null)
            {
                return false;
            }

            target.Name = name;
            update(target);
            Refresh();
            return true;
        }

        /// <summary>
        /// Merges values into one: games with any of them get <paramref name="into"/> instead, and the others are
        /// removed. Returns the number of games changed.
        /// </summary>
        public int Merge(IEnumerable<ManagerItem> items, ManagerItem into)
        {
            var merged = items.Select(a => a.Id).Where(id => id != into.Id).ToHashSet();
            if (merged.Count == 0)
            {
                return 0;
            }

            var changed = Remap(id => merged.Contains(id) ? into.Id : id);
            foreach (var id in merged)
            {
                remove(id);
            }

            Refresh();
            return changed;
        }

        /// <summary>Removes values and takes them off every game. Returns the number of games changed.</summary>
        public int Remove(IEnumerable<ManagerItem> items)
        {
            var removed = items.Select(a => a.Id).ToHashSet();
            if (removed.Count == 0)
            {
                return 0;
            }

            var changed = Remap(id => removed.Contains(id) ? null : id);
            foreach (var id in removed)
            {
                remove(id);
            }

            Refresh();
            return changed;
        }

        /// <summary>Values no game (or emulator profile) uses.</summary>
        public List<ManagerItem> Unused()
        {
            var inUse = database.Games.SelectMany(g => used(g) ?? Enumerable.Empty<Guid>())
                .Concat(OtherUses?.Invoke() ?? Enumerable.Empty<Guid>()).ToHashSet();
            return all().Where(a => a != null && !inUse.Contains(a.Id))
                .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(a => new ManagerItem(a.Id, a.Name, 0)).ToList();
        }

        private int Remap(Func<Guid, Guid?> map)
        {
            var changed = 0;
            using (database.BufferedUpdate())
            {
                foreach (var game in database.Games.ToList())
                {
                    if (remap(game, map))
                    {
                        database.Games.Update(game);
                        changed++;
                    }
                }
            }

            RemapOther?.Invoke(map);
            return changed;
        }

        /// <summary>Maps a list field; null when it ends up empty. True if anything changed.</summary>
        public static bool RemapList(List<Guid> ids, Func<Guid, Guid?> map, Action<List<Guid>> set)
        {
            if (ids == null || ids.Count == 0)
            {
                return false;
            }

            var mapped = ids.Select(map).Where(a => a != null).Select(a => a.Value).Distinct().ToList();
            if (mapped.SequenceEqual(ids))
            {
                return false;
            }

            set(mapped.Count == 0 ? null : mapped);
            return true;
        }

        public static bool RemapOne(Guid id, Func<Guid, Guid?> map, Action<Guid> set)
        {
            if (id == Guid.Empty)
            {
                return false;
            }

            var mapped = map(id) ?? Guid.Empty;
            if (mapped == id)
            {
                return false;
            }

            set(mapped);
            return true;
        }
    }

    /// <summary>Upstream's Library Manager (Library › Library Manager…): the database's lists, one tab each.</summary>
    public partial class LibraryManagerViewModel : ObservableObject
    {
        private readonly GameDatabase database;

        public LibraryManagerViewModel(GameDatabase database)
        {
            this.database = database;
            ManagerField Field<T>(string title, IItemCollection<T> collection, Func<string, T> create,
                Func<Game, IEnumerable<Guid>> used, Func<Game, Func<Guid, Guid?>, bool> remap) where T : DatabaseObject =>
                new(title, database, () => collection, n => create(n), id => collection[id], o => collection.Update((T)o), id => collection.Remove(id), used, remap);

            static bool List(Game g, List<Guid> ids, Func<Guid, Guid?> map, Action<Game, List<Guid>> set) => ManagerField.RemapList(ids, map, v => set(g, v));

            Fields = new List<ManagerField>
            {
                Field("Genres", database.Genres, n => database.Genres.Add(n), g => g.GenreIds, (g, m) => List(g, g.GenreIds, m, (x, v) => x.GenreIds = v)),
                Field("Companies", database.Companies, n => database.Companies.Add(n),
                    g => (g.DeveloperIds ?? new List<Guid>()).Concat(g.PublisherIds ?? new List<Guid>()),
                    (g, m) => List(g, g.DeveloperIds, m, (x, v) => x.DeveloperIds = v) | List(g, g.PublisherIds, m, (x, v) => x.PublisherIds = v)),
                Field("Tags", database.Tags, n => database.Tags.Add(n), g => g.TagIds, (g, m) => List(g, g.TagIds, m, (x, v) => x.TagIds = v)),
                Field("Features", database.Features, n => database.Features.Add(n), g => g.FeatureIds, (g, m) => List(g, g.FeatureIds, m, (x, v) => x.FeatureIds = v)),
                Field("Platforms", database.Platforms, n => database.Platforms.Add(n), g => g.PlatformIds, (g, m) => List(g, g.PlatformIds, m, (x, v) => x.PlatformIds = v)),
                Field("Series", database.Series, n => database.Series.Add(n), g => g.SeriesIds, (g, m) => List(g, g.SeriesIds, m, (x, v) => x.SeriesIds = v)),
                Field("Age Ratings", database.AgeRatings, n => database.AgeRatings.Add(n), g => g.AgeRatingIds, (g, m) => List(g, g.AgeRatingIds, m, (x, v) => x.AgeRatingIds = v)),
                Field("Regions", database.Regions, n => database.Regions.Add(n), g => g.RegionIds, (g, m) => List(g, g.RegionIds, m, (x, v) => x.RegionIds = v)),
                Field("Sources", database.Sources, n => database.Sources.Add(n), g => new[] { g.SourceId }, (g, m) => ManagerField.RemapOne(g.SourceId, m, v => g.SourceId = v)),
                Field("Categories", database.Categories, n => database.Categories.Add(n), g => g.CategoryIds, (g, m) => List(g, g.CategoryIds, m, (x, v) => x.CategoryIds = v)),
                Field("Completion Statuses", database.CompletionStatuses, n => database.CompletionStatuses.Add(n), g => new[] { g.CompletionStatusId },
                    (g, m) => ManagerField.RemapOne(g.CompletionStatusId, m, v => g.CompletionStatusId = v)),
            };

            // Platforms are also used by emulator profiles and scan configurations, as upstream's "remove unused".
            var platforms = Fields.First(a => a.Title == "Platforms");
            platforms.OtherUses = () => database.Emulators.SelectMany(e => e.CustomProfiles ?? new ObservableCollection<CustomEmulatorProfile>())
                .SelectMany(p => p.Platforms ?? new List<Guid>())
                .Concat(database.GameScanners.Select(a => a.OverridePlatformId));
            platforms.RemapOther = map =>
            {
                foreach (var emulator in database.Emulators.ToList())
                {
                    var changed = false;
                    foreach (var profile in emulator.CustomProfiles ?? new ObservableCollection<CustomEmulatorProfile>())
                    {
                        changed |= ManagerField.RemapList(profile.Platforms, map, v => profile.Platforms = v);
                    }

                    if (changed)
                    {
                        database.Emulators.Update(emulator);
                    }
                }

                foreach (var scanner in database.GameScanners.ToList())
                {
                    if (ManagerField.RemapOne(scanner.OverridePlatformId, map, v => scanner.OverridePlatformId = v))
                    {
                        database.GameScanners.Update(scanner);
                    }
                }
            };

            selectedField = Fields[0];
            foreach (var field in Fields)
            {
                field.Refresh();
            }
        }

        public IReadOnlyList<ManagerField> Fields { get; }

        [ObservableProperty]
        private ManagerField selectedField;
    }
}
