using CommunityToolkit.Mvvm.ComponentModel;
using Playnite.Metadata;
using Playnite.SDK;
using System;
using System.Collections.Generic;
using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;
using System.Linq;

namespace Playnite.UI.ViewModels
{
    /// <summary>Which games a metadata download covers (upstream's MetadataGamesSource).</summary>
    public enum MetadataGamesChoice
    {
        All,
        Filtered,
        Selected
    }

    /// <summary>A source in a field's "Ask first" list; a null id is the usual order.</summary>
    public sealed record MetadataSourceOption(string Id, string Name)
    {
        public override string ToString() => Name;
    }

    /// <summary>One row of the Download Metadata window: a field, whether to download it, and the source asked first.</summary>
    public partial class MetadataFieldRow : ObservableObject
    {
        public string Field { get; init; }
        public string Title { get; init; }
        /// <summary>Which sources have this field.</summary>
        public string SourcesText { get; init; }
        /// <summary>False when no source has it (the row is shown, greyed out).</summary>
        public bool IsAvailable { get; init; }
        /// <summary>False for fields no source is asked for (install size).</summary>
        public bool HasSourceChoice { get; init; }
        public IReadOnlyList<MetadataSourceOption> SourceOptions { get; init; }

        [ObservableProperty]
        private bool isOn;

        [ObservableProperty]
        private MetadataSourceOption source;
    }

    /// <summary>
    /// Upstream's Download Metadata window: which games, only empty fields or replace values, and per field
    /// whether to download it and which source to ask first. Field choices are the same as Settings › Metadata.
    /// </summary>
    public partial class DownloadMetadataViewModel : ObservableObject
    {
        private readonly PlayniteSettings settings;

        public DownloadMetadataViewModel(PlayniteSettings settings, IEnumerable<IMetadataSource> sourcesInOrder, int all, int filtered, int selected)
        {
            this.settings = settings;
            AllCount = all;
            FilteredCount = filtered;
            SelectedCount = selected;
            gamesChoice = selected > 1 ? MetadataGamesChoice.Selected : filtered < all ? MetadataGamesChoice.Filtered : MetadataGamesChoice.All;

            var sources = sourcesInOrder.ToList();
            SourceOrderText = sources.Count == 0
                ? "No metadata source is switched on (Settings › Metadata)."
                : "Sources are asked in this order: " + string.Join(", ", sources.Select(a => a.IsReady ? a.Name : $"{a.Name} (not set up)"))
                  + ". A field takes the first one that has it.";
            var options = new[] { new MetadataSourceOption(null, "Usual order") }
                .Concat(sources.Select(a => new MetadataSourceOption(a.Id, a.Name + " first")))
                .ToList();
            settings.MetadataSettings ??= MetadataDownloaderSettings.GetDefaultSettings();
            var preferred = settings.Linux.MetadataFieldSources ?? new Dictionary<string, string>();
            Fields = new (string Field, string Title)[]
            {
                ("Name", "Name"), ("Description", "Description"), ("Genre", "Genres"), ("ReleaseDate", "Release date"),
                ("Developer", "Developers"), ("Publisher", "Publishers"), ("Feature", "Features"), ("Tag", "Tags"), ("Series", "Series"),
                ("AgeRating", "Age rating"), ("Platform", "Platform"), ("Region", "Region"), ("CriticScore", "Critic score"),
                ("CommunityScore", "Community score"), ("Links", "Links"), ("CoverImage", "Cover image"), ("BackgroundImage", "Background image"),
                ("Icon", "Icon"), ("InstallSize", "Install size")
            }.Select(f =>
            {
                var available = SettingsViewModel.FieldSources.TryGetValue(f.Field, out var from);
                var hasChoice = available && f.Field != "InstallSize";
                return new MetadataFieldRow
                {
                    Field = f.Field,
                    Title = f.Title,
                    SourcesText = available ? from : SettingsViewModel.FieldsWithoutSource.TryGetValue(f.Field, out var why) ? why : "No source has this yet",
                    IsAvailable = available,
                    HasSourceChoice = hasChoice,
                    SourceOptions = options,
                    IsOn = available && SettingsViewModel.IsMetadataFieldEnabled(settings, f.Field),
                    Source = options.FirstOrDefault(o => o.Id != null && preferred.TryGetValue(f.Field, out var id) && id == o.Id) ?? options[0]
                };
            }).ToList();
        }

        public int AllCount { get; }
        public int FilteredCount { get; }
        public int SelectedCount { get; }
        public string AllText => $"All games ({AllCount})";
        public string FilteredText => $"Games shown now, with the current filters ({FilteredCount})";
        public string SelectedText => $"Selected games ({SelectedCount})";
        public bool HasSelection => SelectedCount > 0;
        public string SourceOrderText { get; }
        public IReadOnlyList<MetadataFieldRow> Fields { get; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsAll), nameof(IsFiltered), nameof(IsSelected), nameof(GameCount), nameof(CanDownload))]
        private MetadataGamesChoice gamesChoice;

        public bool IsAll { get => GamesChoice == MetadataGamesChoice.All; set { if (value) GamesChoice = MetadataGamesChoice.All; } }
        public bool IsFiltered { get => GamesChoice == MetadataGamesChoice.Filtered; set { if (value) GamesChoice = MetadataGamesChoice.Filtered; } }
        public bool IsSelected { get => GamesChoice == MetadataGamesChoice.Selected; set { if (value) GamesChoice = MetadataGamesChoice.Selected; } }

        public int GameCount => GamesChoice switch
        {
            MetadataGamesChoice.Selected => SelectedCount,
            MetadataGamesChoice.Filtered => FilteredCount,
            _ => AllCount
        };

        /// <summary>Upstream's "skip existing values" (on by default): only empty fields are filled.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Overwrite), nameof(ModeText))]
        private bool onlyEmpty = true;

        public bool Overwrite { get => !OnlyEmpty; set => OnlyEmpty = !value; }

        public string ModeText => OnlyEmpty
            ? "Fields that already have a value are left alone."
            : "Fields with a value are replaced by what the sources have (images too). Links are always added to, never removed.";

        public bool CanDownload => GameCount > 0;

        public void SetAll(bool on)
        {
            foreach (var row in Fields.Where(a => a.IsAvailable))
            {
                row.IsOn = on;
            }
        }

        /// <summary>Keeps the choices (the fields are Settings › Metadata's too) and gives the download's options.</summary>
        public MetadataDownloadOptions Accept()
        {
            var preferred = new Dictionary<string, string>();
            foreach (var row in Fields)
            {
                if (SettingsViewModel.GetMetadataField(settings.MetadataSettings, row.Field) is MetadataFieldSettings field)
                {
                    field.Import = row.IsOn;
                }

                if (row.Source?.Id != null)
                {
                    preferred[row.Field] = row.Source.Id;
                }
            }

            settings.Linux.MetadataFieldSources = preferred;
            var enabled = Fields.Where(a => a.IsOn).Select(a => a.Field).ToHashSet();
            return new MetadataDownloadOptions
            {
                Overwrite = Overwrite,
                IsFieldEnabled = enabled.Contains,
                PreferredSource = preferred
            };
        }
    }
}
