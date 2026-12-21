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

                var text = Regex.Replace(Game.Description, @"<br\s*/?>|</p>|</li>", "\n", RegexOptions.IgnoreCase);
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
