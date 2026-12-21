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
    public record DetailRow(string Label, string Value);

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

        public string PlaytimeText
        {
            get
            {
                var time = TimeSpan.FromSeconds(Game.Playtime);
                if (time.TotalMinutes < 1)
                {
                    return "Not played";
                }

                return time.TotalHours >= 1 ? $"{(int)time.TotalHours} h {time.Minutes} min" : $"{time.Minutes} min";
            }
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

        /// <summary>The overview's detail lines, in upstream's order; empty fields are left out.</summary>
        public System.Collections.Generic.IReadOnlyList<DetailRow> DetailRows
        {
            get
            {
                var rows = new System.Collections.Generic.List<DetailRow>();
                void Add(string label, string value)
                {
                    if (!value.IsNullOrWhiteSpace())
                    {
                        rows.Add(new DetailRow(label, value));
                    }
                }

                Add("Time played", Game.Playtime > 0 ? PlaytimeText : null);
                Add("Last played", Game.LastActivity?.ToString("d"));
                Add("Play count", Game.PlayCount > 0 ? Game.PlayCount.ToString() : null);
                Add("Completion", Game.CompletionStatus?.Name);
                Add("Library", Source);
                Add("Platform", Platforms);
                Add("Genre", GenresText);
                Add("Developer", Join(Game.Developers));
                Add("Publisher", Join(Game.Publishers));
                Add("Release date", Game.ReleaseDate?.ToString());
                Add("Category", Join(Game.Categories));
                Add("Features", Join(Game.Features));
                Add("Tags", Join(Game.Tags));
                Add("Series", Join(Game.Series));
                Add("Age rating", Join(Game.AgeRatings));
                Add("Region", Join(Game.Regions));
                Add("Version", Game.Version);
                Add("Critic score", Game.CriticScore?.ToString());
                Add("Community score", Game.CommunityScore?.ToString());
                Add("User score", Game.UserScore?.ToString());
                Add("Install folder", Game.IsInstalled ? Game.InstallDirectory : null);
                Add("Install size", InstallSizeText);
                Add("Added", AddedText);
                return rows;
            }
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
            Cover = await ImageLoader.LoadAsync(ResolveImage(Game.CoverImage), CoverDecodeWidth);
        }

        public async void EnsureBackground()
        {
            if (backgroundRequested)
            {
                return;
            }

            backgroundRequested = true;
            // Fall back to the cover when there's no background image.
            Background = await ImageLoader.LoadAsync(ResolveImage(Game.BackgroundImage) ?? ResolveImage(Game.CoverImage), BackgroundDecodeWidth);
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
            var imagesChanged = game.CoverImage != Game.CoverImage || game.BackgroundImage != Game.BackgroundImage;
            Game = game;
            if (imagesChanged)
            {
                coverRequested = false;
                backgroundRequested = false;
                EnsureCover();
            }

            OnPropertyChanged(string.Empty);
        }
    }
}
