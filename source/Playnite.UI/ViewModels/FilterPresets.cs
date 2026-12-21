using CommunityToolkit.Mvvm.ComponentModel;
using Playnite.Database;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace Playnite.UI.ViewModels
{
    /// <summary>
    /// Upstream's desktop filter presets: saved filters (and optionally sort and grouping), kept in the
    /// library database so presets made in Windows Playnite show up too. Changing any filter by hand
    /// leaves the preset, as upstream.
    /// </summary>
    public partial class FilterPresets : ObservableObject
    {
        private readonly GameDatabase database;
        private readonly LibraryViewModel library;
        private readonly PlayniteSettings settings;
        private bool applying;

        public FilterPresets(GameDatabase database, LibraryViewModel library, PlayniteSettings settings)
        {
            this.database = database;
            this.library = library;
            this.settings = settings;
            library.Filters.Changed += LeaveOnChange;
            library.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(LibraryViewModel.SearchText) or nameof(LibraryViewModel.GroupBy)
                    || (Active?.SortingOrder != null && e.PropertyName is nameof(LibraryViewModel.Sort) or nameof(LibraryViewModel.SortDescending)))
                {
                    LeaveOnChange();
                }
            };

            var saved = settings?.SelectedFilterPreset ?? Guid.Empty;
            if (saved != Guid.Empty && database.FilterPresets?[saved] is FilterPreset preset)
            {
                Active = preset;
            }
        }

        public List<FilterPreset> Presets => database.GetSortedFilterPresets();

        public bool HasPresets => Presets.Count > 0;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasActive))]
        private FilterPreset active;

        public bool HasActive => Active != null;

        partial void OnActiveChanged(FilterPreset value)
        {
            if (settings != null)
            {
                settings.SelectedFilterPreset = value?.Id ?? Guid.Empty;
            }

            if (value != null)
            {
                Apply(value);
            }
        }

        private void LeaveOnChange()
        {
            if (!applying && Active != null)
            {
                Active = null;
            }
        }

        private void Apply(FilterPreset preset)
        {
            applying = true;
            try
            {
                library.SearchText = preset.Settings?.Name ?? string.Empty;
                if (preset.SortingOrder is SortOrder order && ToLibrarySort(order) is LibrarySort sort)
                {
                    library.Sort = sort;
                }

                if (preset.SortingOrderDirection is SortOrderDirection direction)
                {
                    library.SortDescending = direction == SortOrderDirection.Descending;
                }

                if (preset.GroupingOrder is GroupableField group)
                {
                    library.GroupBy = group;
                }

                library.Filters.Apply(preset.Settings);
            }
            finally
            {
                applying = false;
            }

            library.SelectedGame = library.Games.FirstOrDefault();
        }

        /// <summary>
        /// Saves the current filters under this name (replacing a preset with the same name), as upstream's
        /// "Save filter preset"; <paramref name="withView"/> keeps sort and grouping too.
        /// </summary>
        public FilterPreset Save(string name, bool withView, bool showInFullscreen)
        {
            name = name?.Trim();
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }

            var preset = new FilterPreset
            {
                Name = name,
                Settings = library.Filters.ToPresetSettings(library.SearchText),
                ShowInFullscreeQuickSelection = showInFullscreen
            };
            if (withView)
            {
                preset.SortingOrder = ToSortOrder(library.Sort);
                preset.SortingOrderDirection = library.SortDescending ? SortOrderDirection.Descending : SortOrderDirection.Ascending;
                preset.GroupingOrder = library.GroupBy;
            }

            var existing = FindByName(name);
            if (existing != null)
            {
                preset.Id = existing.Id;
                database.FilterPresets.Update(preset);
            }
            else
            {
                database.FilterPresets.Add(preset);
            }

            Changed();
            applying = true;
            Active = database.FilterPresets[preset.Id];
            applying = false;
            return Active;
        }

        public FilterPreset FindByName(string name) =>
            database.FilterPresets.FirstOrDefault(a => string.Equals(a.Name, name?.Trim(), StringComparison.CurrentCultureIgnoreCase));

        public void Rename(FilterPreset preset, string name, bool showInFullscreen)
        {
            preset = preset == null ? null : database.FilterPresets[preset.Id];
            if (preset == null || string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            preset.Name = name.Trim();
            preset.ShowInFullscreeQuickSelection = showInFullscreen;
            database.FilterPresets.Update(preset);
            Changed();
        }

        public void Remove(FilterPreset preset)
        {
            if (preset == null || database.FilterPresets[preset.Id] == null)
            {
                return;
            }

            database.FilterPresets.Remove(preset.Id);
            if (Active?.Id == preset.Id)
            {
                Active = null;
            }

            Changed();
        }

        private void Changed()
        {
            OnPropertyChanged(nameof(Presets));
            OnPropertyChanged(nameof(HasPresets));
        }

        private static readonly (LibrarySort Sort, SortOrder Order)[] sortMap =
        {
            (LibrarySort.Name, SortOrder.Name),
            (LibrarySort.LastPlayed, SortOrder.LastActivity),
            (LibrarySort.Playtime, SortOrder.Playtime),
            (LibrarySort.RecentlyAdded, SortOrder.Added),
            (LibrarySort.Platform, SortOrder.Platforms),
            (LibrarySort.Library, SortOrder.Library),
            (LibrarySort.Developer, SortOrder.Developers),
            (LibrarySort.Publisher, SortOrder.Publishers),
            (LibrarySort.ReleaseDate, SortOrder.ReleaseDate),
            (LibrarySort.Genre, SortOrder.Genres),
            (LibrarySort.Category, SortOrder.Categories),
            (LibrarySort.Features, SortOrder.Features),
            (LibrarySort.Tag, SortOrder.Tags),
            (LibrarySort.Installed, SortOrder.IsInstalled),
            (LibrarySort.InstallFolder, SortOrder.InstallDirectory),
            (LibrarySort.InstallSize, SortOrder.InstallSize),
            (LibrarySort.RomPath, SortOrder.RomList),
            (LibrarySort.RecentActivity, SortOrder.RecentActivity),
            (LibrarySort.PlayCount, SortOrder.PlayCount),
            (LibrarySort.CompletionStatus, SortOrder.CompletionStatus),
            (LibrarySort.Series, SortOrder.Series),
            (LibrarySort.Version, SortOrder.Version),
            (LibrarySort.AgeRating, SortOrder.AgeRatings),
            (LibrarySort.Region, SortOrder.Regions),
            (LibrarySort.Source, SortOrder.Source),
            (LibrarySort.Modified, SortOrder.Modified),
            (LibrarySort.UserScore, SortOrder.UserScore),
            (LibrarySort.CriticScore, SortOrder.CriticScore),
            (LibrarySort.CommunityScore, SortOrder.CommunityScore),
        };

        public static SortOrder ToSortOrder(LibrarySort sort) => sortMap.First(a => a.Sort == sort).Order;

        public static LibrarySort? ToLibrarySort(SortOrder order) =>
            sortMap.Any(a => a.Order == order) ? sortMap.First(a => a.Order == order).Sort : null;
    }
}
