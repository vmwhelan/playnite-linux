using CommunityToolkit.Mvvm.ComponentModel;
using Playnite.Common;
using Playnite.Libraries;
using Playnite.Linux;
using Playnite.Metadata;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace Playnite.UI.ViewModels
{
    /// <summary>A library on the wizard's import page: whether it's found here, and whether to import it.</summary>
    public sealed partial class FirstRunLibrary : ObservableObject
    {
        public FirstRunLibrary(LocalLibraryPlugin library, bool include)
        {
            Library = library;
            this.include = include;
        }

        public LocalLibraryPlugin Library { get; }
        public string Name => Library.Name == "Heroic"
            ? "Heroic (games added to Heroic by hand)"
            : Library.Launcher?.Contains(Library.Name, StringComparison.OrdinalIgnoreCase) != false ? Library.Name : $"{Library.Name} (through {Library.Launcher})";
        public bool IsFound => Library.IsAvailable;
        public string Status => IsFound
            ? Library is LutrisLibrary
                ? "Found. Also brings in games you own on the stores connected in Lutris."
                : "Found on this computer."
            : $"{Library.Launcher} isn't installed (or has no games yet).";

        [ObservableProperty]
        private bool include;
    }

    /// <summary>
    /// Upstream's first-time setup, for Linux: which libraries to import, metadata (IGDB credentials before
    /// anything is imported, so new games get IGDB data straight away), then the first import.
    /// </summary>
    public partial class FirstRunViewModel : ObservableObject
    {
        public enum WizardPage
        {
            Welcome,
            Libraries,
            Metadata,
            Finish
        }

        public const string TwitchConsoleUrl = "https://dev.twitch.tv/console/apps/create";

        private readonly PlayniteSettings settings;
        private readonly Func<IgdbMetadata> igdb;

        public FirstRunViewModel(PlayniteSettings settings, IEnumerable<LocalLibraryPlugin> libraries, Func<IgdbMetadata> igdb)
        {
            this.settings = settings;
            this.igdb = igdb;
            var linux = settings.Linux;
            Libraries = libraries.Select(a => new FirstRunLibrary(a, linux.IsLibraryEnabled(a.Id) && a.IsAvailable)).ToList();
            igdbClientId = linux.IgdbClientId;
            igdbClientSecret = linux.IgdbClientSecret;
            steamApiKey = linux.SteamApiKey;
            // On by default here: the point of setting up IGDB first is that new games arrive complete.
            downloadMetadata = linux.DownloadMetadataForNewGames || !settings.FirstTimeWizardComplete;
        }

        public IReadOnlyList<FirstRunLibrary> Libraries { get; }

        public bool HasSteam => Libraries.Any(a => a.Library is SteamLibrary && a.IsFound);

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsWelcome), nameof(IsLibraries), nameof(IsMetadata), nameof(IsFinish), nameof(CanGoBack), nameof(NextText), nameof(StepText), nameof(Summary))]
        private WizardPage page = WizardPage.Welcome;

        public bool IsWelcome => Page == WizardPage.Welcome;
        public bool IsLibraries => Page == WizardPage.Libraries;
        public bool IsMetadata => Page == WizardPage.Metadata;
        public bool IsFinish => Page == WizardPage.Finish;
        public bool CanGoBack => Page != WizardPage.Welcome;
        public string NextText => Page == WizardPage.Finish ? "Finish" : "Next";
        public string StepText => $"Step {(int)Page + 1} of 4";

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasIgdb), nameof(Summary))]
        private string igdbClientId;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasIgdb), nameof(Summary))]
        private string igdbClientSecret;

        [ObservableProperty]
        private string steamApiKey;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Summary))]
        private bool downloadMetadata;

        [ObservableProperty]
        private string igdbStatus;

        [ObservableProperty]
        private bool isTesting;

        public bool HasIgdb => !IgdbClientId.IsNullOrWhiteSpace() && !IgdbClientSecret.IsNullOrWhiteSpace();

        /// <summary>The Finish page: what happens when you press Finish.</summary>
        public string Summary
        {
            get
            {
                var chosen = Libraries.Where(a => a.Include).Select(a => a.Library.Name).ToList();
                var import = chosen.Count == 0
                    ? "No library is selected, so nothing is imported now. Add games from the Playnite menu (Add Game) or turn libraries on in Settings › Libraries."
                    : $"Playnite will now import your games from {string.Join(", ", chosen)}.";
                var metadata = !DownloadMetadata
                    ? "Metadata isn't downloaded automatically; use Library › Download Metadata… when you want it."
                    : HasIgdb
                        ? $"New games then get descriptions, genres and artwork from {SourceOrderText(true)}, each next source filling what's still empty."
                        : $"New games then get metadata from {SourceOrderText(false)}. IGDB isn't set up; you can add it later in Settings › Metadata.";
                return $"{import}\n\n{metadata}\n\nEverything here can be changed later in Settings (F4).";
            }
        }

        private static readonly Dictionary<string, string> sourceNames = new()
        {
            ["steam"] = "the Steam Store (Steam games)",
            ["igdb"] = "IGDB",
            ["launchbox"] = "LaunchBox (once its database is downloaded)"
        };

        /// <summary>The sources in the order Settings › Metadata asks them.</summary>
        private string SourceOrderText(bool withIgdb)
        {
            var names = (settings.Linux.MetadataSourceOrder ?? new List<string>())
                .Where(id => sourceNames.ContainsKey(id) && (withIgdb || id != "igdb") && settings.Linux.DisabledMetadataSources?.Contains(id) != true)
                .Select(id => sourceNames[id]).ToList();
            return names.Count switch
            {
                0 => "no source (all are switched off in Settings › Metadata)",
                1 => names[0],
                _ => string.Join(", then ", names)
            };
        }

        public void Next()
        {
            if (Page == WizardPage.Libraries)
            {
                OnPropertyChanged(nameof(Summary));
            }

            if (Page < WizardPage.Finish)
            {
                Page++;
            }
        }

        public void Back()
        {
            if (Page > WizardPage.Welcome)
            {
                Page--;
            }
        }

        /// <summary>Checks the IGDB credentials with Twitch (only when you press Test).</summary>
        public async Task TestIgdb()
        {
            if (!HasIgdb)
            {
                IgdbStatus = "Enter both the Client ID and the Client Secret first.";
                return;
            }

            Apply();
            IsTesting = true;
            IgdbStatus = "Checking with Twitch…";
            try
            {
                var source = igdb?.Invoke();
                var error = source == null ? "IGDB isn't available." : await Task.Run(source.TestConnection);
                IgdbStatus = error == null ? "Works. IGDB is ready." : "Didn't work: " + error;
            }
            finally
            {
                IsTesting = false;
            }
        }

        /// <summary>Writes the choices to the settings (Finish, or before testing IGDB).</summary>
        public void Apply()
        {
            var linux = settings.Linux;
            foreach (var library in Libraries)
            {
                linux.SetLibraryEnabled(library.Library.Id, library.Include);
            }

            linux.IgdbClientId = IgdbClientId.IsNullOrWhiteSpace() ? null : IgdbClientId.Trim();
            linux.IgdbClientSecret = IgdbClientSecret.IsNullOrWhiteSpace() ? null : IgdbClientSecret.Trim();
            linux.SteamApiKey = SteamApiKey.IsNullOrWhiteSpace() ? null : SteamApiKey.Trim();
            linux.DownloadMetadataForNewGames = DownloadMetadata;
        }

        /// <summary>Finish: saves everything and marks the wizard done. True when there's something to import.</summary>
        public bool Finish()
        {
            Apply();
            settings.FirstTimeWizardComplete = true;
            settings.SaveSettings();
            return Libraries.Any(a => a.Include);
        }
    }
}
