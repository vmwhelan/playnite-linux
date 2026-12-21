using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Playnite.Database;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.UI.Services;
using System;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace Playnite.UI.ViewModels
{
    /// <summary>One "label: value" line of the game overview.</summary>
    /// <summary>
    /// One value of a details line. Like upstream, values are links: a library, genre, company...
    /// filters the library by it, the install folder opens, a web link opens.
    /// </summary>
    public record DetailValue(string Text, string FilterGroup = null, System.Guid FilterId = default, string Url = null, string Folder = null)
    {
        public bool IsLink => FilterGroup != null || Url != null || Folder != null;
        public bool IsText => !IsLink;
    }

    public record DetailRow(string Label, System.Collections.Generic.IReadOnlyList<DetailValue> Values)
    {
        public string Value => string.Join(", ", Values.Select(a => a.Text));
    }

    public partial class GameViewModel : ObservableObject
    {
        public const int CoverDecodeWidth = 300;
        public const int BackgroundDecodeWidth = 1920;

        private readonly GameDatabase database;
        private bool coverRequested;
        private bool backgroundRequested;

        public Game Game { get; private set; }

        [ObservableProperty]
        private Bitmap cover;

        [ObservableProperty]
        private Bitmap background;

        private Bitmap icon;
        private bool iconRequested;

        // The image files last loaded. The database updates the same Game object this view model
        // holds, so a changed image is noticed by comparing against these, not against Game.
        private string loadedCover;
        private string loadedBackground;
        private string loadedIcon;

        /// <summary>Upstream's default game icon (the dark Playnite logo), for games without one.</summary>
        public static Bitmap DefaultIcon { get; } = LoadDefaultIcon();

        private static Bitmap LoadDefaultIcon()
        {
            try
            {
                using var stream = Avalonia.Platform.AssetLoader.Open(new Uri("avares://Playnite.UI/Assets/Images/applogo_dark.png"));
                return Bitmap.DecodeToWidth(stream, 48);
            }
            catch
            {
                return null; // no Avalonia assets (core tests)
            }
        }

        /// <summary>The game's icon, loaded the first time a list shows it.</summary>
        public Bitmap Icon
        {
            get
            {
                EnsureIcon();
                return icon ?? DefaultIcon;
            }
        }

        private async void EnsureIcon()
        {
            if (iconRequested)
            {
                return;
            }

            iconRequested = true;
            loadedIcon = Game.Icon;
            var path = ResolveImage(Game.Icon);
            if (path == null)
            {
                return;
            }

            var loaded = await ImageLoader.LoadAsync(path, 48);
            if (loadedIcon == Game.Icon && ResolveImage(Game.Icon) == path)
            {
                icon = loaded;
                OnPropertyChanged(nameof(Icon));
            }
        }

        public GameViewModel(Game game, GameDatabase database)
        {
            this.database = database;
            Game = game;
        }

        public Guid Id => Game.Id;
        public string Name => Game.Name ?? string.Empty;
        public string SortingName => (Game.SortingName.IsNullOrEmpty() ? Game.Name : Game.SortingName) ?? string.Empty;
        public bool IsInstalled => Game.IsInstalled;
        public bool IsRunning => Game.IsRunning;
        public bool IsLaunching => Game.IsLaunching;
        public bool IsInstalling => Game.IsInstalling;
        public bool IsUninstalling => Game.IsUninstalling;
        public bool IsBusy => Game.IsLaunching || Game.IsRunning || Game.IsInstalling || Game.IsUninstalling;
        public bool CanStopTracking => IsBusy;
        public string StopText => Game.IsInstalling || Game.IsUninstalling ? "Stop waiting" : "Stop tracking";

        /// <summary>Label of the main button: Play for installed (or self-added) games, Install otherwise.</summary>
        public string PrimaryActionText =>
            Game.IsInstalling ? "Installing…" :
            Game.IsUninstalling ? "Uninstalling…" :
            Game.IsInstalled || !IsLibraryGame ? "Play" : "Install";
        public bool IsLibraryGame => Game.PluginId != Guid.Empty;
        public bool HasCover => Cover != null;
        public string Initials => string.Concat(Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(a => char.ToUpperInvariant(a[0])));
        public string Platforms => string.Join(", ", Game.Platforms?.Select(a => a.Name) ?? Enumerable.Empty<string>());
        public string Source => Game.Source?.Name ?? string.Empty;
        public ulong PlaytimeSeconds => Game.Playtime;
        public DateTime? LastActivity => Game.LastActivity;
        public DateTime? Added => Game.Added;

        public string PlaytimeText => FormatPlaytime(Game.Playtime);

        public static string FormatPlaytime(ulong seconds)
        {
            var time = TimeSpan.FromSeconds(seconds);
            if (time.TotalMinutes < 1)
            {
                return "Not played";
            }

            return time.TotalHours >= 1 ? $"{(int)time.TotalHours} h {time.Minutes} min" : $"{time.Minutes} min";
        }

        public string LastPlayedText => Game.LastActivity?.ToString("d") ?? "Never";

        public bool IsFavorite => Game.Favorite;
        public bool IsHidden => Game.Hidden;
        public string FavoriteMenuText => Game.Favorite ? "Remove from favorites" : "Add to favorites";
        public string HiddenMenuText => Game.Hidden ? "Unhide" : "Hide";
        public string ReleaseYearText => Game.ReleaseYear?.ToString() ?? string.Empty;
        public string AddedText => Game.Added?.ToString("d") ?? string.Empty;
        public string InstallSizeText => Game.InstallSize is ulong size && size > 0 ? FormatSize(size) : string.Empty;
        public string GenresText => Join(Game.Genres);
        public bool HasDescription => !Game.Description.IsNullOrWhiteSpace();

        /// <summary>No description or genres yet: a metadata download would add something.</summary>
        public bool NeedsMetadata => Game.Description.IsNullOrWhiteSpace() && (Game.GenreIds == null || Game.GenreIds.Count == 0);
        public System.Collections.Generic.IReadOnlyList<Link> Links =>
            Game.Links?.Where(a => !a.Url.IsNullOrWhiteSpace()).ToList() ?? new System.Collections.Generic.List<Link>();
        public bool HasLinks => Links.Count > 0;

        /// <summary>Which fields the details panes show (Settings › Appearance › Details View).</summary>
        public static Playnite.DetailsVisibilitySettings Visibility { get; set; } = new Playnite.DetailsVisibilitySettings();

        public bool ShowLinks => HasLinks && Visibility.Links;
        public bool ShowDescription => HasDescription && Visibility.Description;
        public bool ShowCover => Visibility.CoverImage;
        public bool ShowBackground => Visibility.BackgroundImage;

        /// <summary>Re-reads everything after settings change.</summary>
        public void RefreshAll() => OnPropertyChanged(string.Empty);

        /// <summary>The overview's detail lines, in upstream's order; empty fields are left out.</summary>
        public System.Collections.Generic.IReadOnlyList<DetailRow> DetailRows
        {
            get
            {
                var rows = new System.Collections.Generic.List<DetailRow>();
                var V = Visibility;
                void Add(bool visible, string label, params DetailValue[] values)
                {
                    var list = values.Where(a => a != null && !a.Text.IsNullOrWhiteSpace()).ToList();
                    if (visible && list.Count > 0)
                    {
                        rows.Add(new DetailRow(label, list));
                    }
                }

                DetailValue Text(string text) => text.IsNullOrWhiteSpace() ? null : new DetailValue(text);
                DetailValue[] Items<T>(string group, System.Collections.Generic.IEnumerable<T> items) where T : DatabaseObject =>
                    items?.Where(a => a != null).Select(a => new DetailValue(a.Name, group, a.Id)).ToArray() ?? System.Array.Empty<DetailValue>();

                Add(V.PlayTime, "Time Played", Text(Game.Playtime > 0 ? PlaytimeText : "Not Played"));
                Add(V.LastPlayed, "Last Played", Text(LastPlayedRelativeText));
                Add(V.RecentActivity, "Recent Activity", Text(RecentActivityText));
                Add(V.PlayTime, "Play Count", Text(Game.PlayCount > 0 ? Game.PlayCount.ToString() : null));
                Add(V.InstallDirectory, "Installation Folder",
                    Game.IsInstalled && !Game.InstallDirectory.IsNullOrWhiteSpace() ? new DetailValue(Game.InstallDirectory, Folder: Game.InstallDirectory) : null);
                Add(V.InstallSize, "Install Size", Text(InstallSizeText));
                Add(V.CompletionStatus, "Completion Status", Game.CompletionStatus == null ? null : new DetailValue(Game.CompletionStatus.Name, "Completion", Game.CompletionStatus.Id));
                Add(V.Library, "Library", Game.Source == null ? null : new DetailValue(Game.Source.Name, "Library", Game.Source.Id));
                Add(V.Platform, "Platform", Items("Platform", Game.Platforms));
                Add(V.Genres, "Genre", Items("Genre", Game.Genres));
                Add(V.Developers, "Developer", Items("Developer", Game.Developers));
                Add(V.Publishers, "Publisher", Items("Publisher", Game.Publishers));
                Add(V.ReleaseDate, "Release Date", Text(ReleaseDateText));
                Add(V.Categories, "Category", Items("Category", Game.Categories));
                Add(V.Features, "Features", Items("Features", Game.Features));
                Add(V.Tags, "Tags", Items("Tags", Game.Tags));
                Add(V.Series, "Series", Items<Series>(null, Game.Series).Select(a => new DetailValue(a.Text)).ToArray());
                Add(V.AgeRating, "Age Rating", Items<AgeRating>(null, Game.AgeRatings).Select(a => new DetailValue(a.Text)).ToArray());
                Add(V.Region, "Region", Items<Region>(null, Game.Regions).Select(a => new DetailValue(a.Text)).ToArray());
                Add(V.Version, "Version", Text(Game.Version));
                Add(V.CriticScore, "Critic Score", Text(Game.CriticScore?.ToString()));
                Add(V.CommunityScore, "Community Score", Text(Game.CommunityScore?.ToString()));
                Add(V.UserScore, "User Score", Text(Game.UserScore?.ToString()));
                Add(V.Added, "Added", Text(AddedText));
                Add(V.Links, "Links", Links.Select(a => new DetailValue(a.Name.IsNullOrWhiteSpace() ? a.Url : a.Name, Url: a.Url)).ToArray());
                return rows;
            }
        }

        /// <summary>Upstream's "Recent Activity": the later of last played and added, as Today, Yesterday or the date.</summary>
        public string RecentActivityText => RelativeDate(Game.RecentActivity) ?? string.Empty;

        /// <summary>Last played as upstream shows it: Today, Yesterday, the date, or Never.</summary>
        public string LastPlayedRelativeText => RelativeDate(Game.LastActivity) ?? "Never";

        private static string RelativeDate(System.DateTime? date)
        {
            if (date is not System.DateTime value)
            {
                return null;
            }

            var days = (System.DateTime.Today - value.Date).TotalDays;
            return days <= 0 ? "Today" : days == 1 ? "Yesterday" : value.ToString("d");
        }

        public string ReleaseDateText => Game.ReleaseDate?.ToString() ?? string.Empty;

        /// <summary>Names libraries by plugin id; set by the library view model.</summary>
        public static Func<Guid, string> LibraryNameLookup { get; set; } = _ => string.Empty;

        public string LibraryNameText => LibraryNameLookup(Game.PluginId);

        /// <summary>What the list view shows in a column, as upstream's list view does.</summary>
        public string FieldText(LibrarySort field) => field switch
        {
            LibrarySort.Name => Name,
            LibrarySort.Platform => Platforms,
            LibrarySort.Library => LibraryNameText,
            LibrarySort.Developer => Join(Game.Developers),
            LibrarySort.Publisher => Join(Game.Publishers),
            LibrarySort.ReleaseDate => ReleaseDateText,
            LibrarySort.Genre => GenresText,
            LibrarySort.Category => Join(Game.Categories),
            LibrarySort.Features => Join(Game.Features),
            LibrarySort.Tag => Join(Game.Tags),
            LibrarySort.Installed => Game.IsInstalled ? "Installed" : "Uninstalled",
            LibrarySort.InstallFolder => Game.InstallDirectory ?? string.Empty,
            LibrarySort.InstallSize => InstallSizeText,
            LibrarySort.RomPath => Game.Roms?.FirstOrDefault()?.Path ?? string.Empty,
            LibrarySort.LastPlayed => LastPlayedRelativeText,
            LibrarySort.RecentActivity => RecentActivityText,
            LibrarySort.Playtime => Game.Playtime > 0 ? PlaytimeText : "Not Played",
            LibrarySort.PlayCount => Game.PlayCount.ToString(),
            LibrarySort.CompletionStatus => Game.CompletionStatus?.Name ?? string.Empty,
            LibrarySort.Series => Join(Game.Series),
            LibrarySort.Version => Game.Version ?? string.Empty,
            LibrarySort.AgeRating => Join(Game.AgeRatings),
            LibrarySort.Region => Join(Game.Regions),
            LibrarySort.Source => Source,
            LibrarySort.RecentlyAdded => AddedText,
            LibrarySort.Modified => Game.Modified?.ToString("d") ?? string.Empty,
            LibrarySort.UserScore => Game.UserScore?.ToString() ?? string.Empty,
            LibrarySort.CriticScore => Game.CriticScore?.ToString() ?? string.Empty,
            LibrarySort.CommunityScore => Game.CommunityScore?.ToString() ?? string.Empty,
            _ => string.Empty
        };

        /// <summary>The value games are sorted by; null sorts last. Null for Name (sorted by sorting name).</summary>
        public static Func<GameViewModel, IComparable> SortValue(LibrarySort field)
        {
            static IComparable TextOrNull(string text) => text.IsNullOrWhiteSpace() ? null : text;
            return field switch
            {
                LibrarySort.Name => null,
                LibrarySort.LastPlayed => a => a.Game.LastActivity,
                LibrarySort.RecentActivity => a => a.Game.RecentActivity,
                LibrarySort.Playtime => a => a.Game.Playtime,
                LibrarySort.PlayCount => a => a.Game.PlayCount,
                LibrarySort.RecentlyAdded => a => a.Game.Added,
                LibrarySort.Modified => a => a.Game.Modified,
                LibrarySort.ReleaseDate => a => a.Game.ReleaseDate,
                LibrarySort.InstallSize => a => a.Game.InstallSize,
                LibrarySort.Installed => a => a.Game.IsInstalled ? 0 : 1,
                LibrarySort.UserScore => a => a.Game.UserScore,
                LibrarySort.CriticScore => a => a.Game.CriticScore,
                LibrarySort.CommunityScore => a => a.Game.CommunityScore,
                _ => a => TextOrNull(a.FieldText(field))
            };
        }

        private static string Join<T>(System.Collections.Generic.IEnumerable<T> items) where T : DatabaseObject =>
            items == null ? string.Empty : string.Join(", ", items.Where(a => a != null).Select(a => a.Name));

        public static string FormatSize(ulong bytes)
        {
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            double value = bytes;
            var unit = 0;
            while (value >= 1024 && unit < units.Length - 1)
            {
                value /= 1024;
                unit++;
            }

            return unit == 0 ? $"{bytes} B" : $"{value:0.#} {units[unit]}";
        }

        public string StateText =>
            Game.IsInstalling ? $"Installing through {Source}. Playnite notices when it's done." :
            Game.IsUninstalling ? $"Uninstalling through {Source}. Playnite notices when it's done." :
            Game.IsLaunching ? ResourceProvider.GetString(LOC.GameLaunching) :
            Game.IsRunning ? ResourceProvider.GetString(LOC.GameRunning) :
            Game.IsInstalled ? ResourceProvider.GetString(LOC.GameIsInstalledTitle) : "Not installed";

        /// <summary>Description as plain text (stored as HTML).</summary>
        public string DescriptionText
        {
            get
            {
                if (Game.Description.IsNullOrWhiteSpace())
                {
                    return string.Empty;
                }

                var text = Regex.Replace(Game.Description, @"<br\s*/?>|</p>|</li>|</h\d>", "\n", RegexOptions.IgnoreCase);
                text = Regex.Replace(text, "<[^>]+>", string.Empty);
                return Regex.Replace(WebUtility.HtmlDecode(text), @"\n{3,}", "\n\n").Trim();
            }
        }

        partial void OnCoverChanged(Bitmap value) => OnPropertyChanged(nameof(HasCover));

        /// <summary>Starts loading the cover once; the grid calls this when the item is shown.</summary>
        public async void EnsureCover()
        {
            if (coverRequested)
            {
                return;
            }

            coverRequested = true;
            var source = Game.CoverImage;
            loadedCover = source;
            var loaded = await ImageLoader.LoadAsync(ResolveImage(source), CoverDecodeWidth);
            if (Game.CoverImage == source)
            {
                // A newer image may have been chosen while this one decoded.
                Cover = loaded;
            }
        }

        public async void EnsureBackground()
        {
            if (backgroundRequested)
            {
                return;
            }

            backgroundRequested = true;
            var (background, cover) = (Game.BackgroundImage, Game.CoverImage);
            loadedBackground = background;
            // Fall back to the cover when there's no background image.
            var loaded = await ImageLoader.LoadAsync(ResolveImage(background) ?? ResolveImage(cover), BackgroundDecodeWidth);
            if (Game.BackgroundImage == background && (!background.IsNullOrEmpty() || Game.CoverImage == cover))
            {
                Background = loaded;
            }
        }

        private string ResolveImage(string dbPath)
        {
            if (dbPath.IsNullOrEmpty() || dbPath.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return System.IO.Path.IsPathRooted(dbPath) ? dbPath : database.GetFullFilePath(dbPath);
        }

        public void Update(Game game)
        {
            Game = game;
            if (iconRequested && game.Icon != loadedIcon)
            {
                iconRequested = false;
                icon = null;
            }

            var coverChanged = coverRequested && game.CoverImage != loadedCover;
            // The background falls back to the cover, so a new cover can change it too.
            var backgroundChanged = backgroundRequested &&
                (game.BackgroundImage != loadedBackground || (game.BackgroundImage.IsNullOrEmpty() && coverChanged));
            if (coverChanged)
            {
                coverRequested = false;
                EnsureCover();
            }

            if (backgroundChanged)
            {
                backgroundRequested = false;
                EnsureBackground();
            }

            OnPropertyChanged(string.Empty);
        }
    }
}
