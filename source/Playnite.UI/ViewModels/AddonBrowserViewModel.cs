using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Playnite.Linux.Addons;
using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite.UI.ViewModels
{
    /// <summary>One add-on in the browser.</summary>
    public partial class AddonBrowserItem : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        public CatalogAddon Addon { get; }

        public AddonBrowserItem(CatalogAddon addon)
        {
            Addon = addon;
        }

        public string Name => Addon.Name;
        public string Details => string.Join(" · ", new[] { Addon.TypeName, Addon.Author.IsNullOrWhiteSpace() ? null : $"by {Addon.Author}" }.Where(a => a != null));
        public string Summary => Addon.ShortDescription;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasStatus))]
        private string status;

        /// <summary>Known not to run here (an earlier check of its package).</summary>
        [ObservableProperty]
        private bool isIncompatible;

        [ObservableProperty]
        private bool isInstalled;

        public bool HasStatus => !Status.IsNullOrEmpty();
    }

    /// <summary>
    /// The add-on browser: Windows Playnite's catalog of extensions, searched and installed from here. Installing
    /// downloads the package and checks it first; what can't run here is refused, and remembered, so the list
    /// marks it next time.
    /// </summary>
    public partial class AddonBrowserViewModel : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
    {
        private readonly AddonCatalog catalog;
        private readonly HashSet<string> installedIds;
        private List<AddonBrowserItem> all = new();
        private Dictionary<string, string> checks = new();

        /// <summary>Earlier package checks (add-on id → why it can't run), kept in the cache folder.</summary>
        public static string ChecksFile => Path.Combine(PlaynitePaths.DataCachePath, "addon-checks.json");

        public AddonBrowserViewModel(AddonCatalog catalog, IEnumerable<string> installedIds)
        {
            this.catalog = catalog;
            this.installedIds = new HashSet<string>(installedIds ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(ChecksFile))
                {
                    checks = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(ChecksFile)) ?? new();
                }
            }
            catch (Exception e) when (e is IOException or JsonException)
            {
                LogManager.GetLogger().Warn($"Failed to read the add-on checks: {e.Message}");
            }
        }

        [ObservableProperty]
        private IReadOnlyList<AddonBrowserItem> items = Array.Empty<AddonBrowserItem>();

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasSelection))]
        [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
        private AddonBrowserItem selected;

        public bool HasSelection => Selected != null;

        [ObservableProperty]
        private string searchText = string.Empty;

        /// <summary>Show add-ons already known not to run here.</summary>
        [ObservableProperty]
        private bool showIncompatible = true;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(InstallCommand))]
        private bool isBusy;

        [ObservableProperty]
        private string status;

        /// <summary>An add-on was installed this time (Playnite needs a restart to load it).</summary>
        [ObservableProperty]
        private bool installedSome;

        partial void OnSearchTextChanged(string value) => Filter();
        partial void OnShowIncompatibleChanged(bool value) => Filter();

        public async Task Load(CancellationToken cancelToken = default)
        {
            IsBusy = true;
            Status = "Loading the add-on catalog…";
            try
            {
                var addons = await catalog.GetExtensions(cancelToken);
                all = addons.Select(a => new AddonBrowserItem(a)
                {
                    IsInstalled = installedIds.Contains(a.AddonId),
                    IsIncompatible = checks.ContainsKey(a.AddonId),
                    Status = installedIds.Contains(a.AddonId) ? "Installed" : checks.TryGetValue(a.AddonId, out var why) ? "Can't run here: " + why : null
                }).ToList();
                Status = $"{all.Count} add-ons in Windows Playnite's catalog. Most are made for Windows and can't run here; installing checks first.";
            }
            catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or JsonException)
            {
                Status = $"The catalog couldn't be loaded: {e.Message}";
            }
            finally
            {
                IsBusy = false;
            }

            Filter();
        }

        private void Filter()
        {
            var text = SearchText?.Trim() ?? string.Empty;
            Items = all.Where(a => ShowIncompatible || !a.IsIncompatible)
                .Where(a => text.Length == 0
                    || a.Name?.Contains(text, StringComparison.CurrentCultureIgnoreCase) == true
                    || a.Addon.Author?.Contains(text, StringComparison.CurrentCultureIgnoreCase) == true
                    || a.Summary?.Contains(text, StringComparison.CurrentCultureIgnoreCase) == true
                    || a.Addon.Tags?.Any(t => t.Contains(text, StringComparison.CurrentCultureIgnoreCase)) == true)
                .ToList();
            if (Selected != null && !Items.Contains(Selected))
            {
                Selected = Items.FirstOrDefault();
            }
        }

        private bool CanInstall() => Selected != null && !IsBusy;

        [RelayCommand(CanExecute = nameof(CanInstall))]
        private async Task Install()
        {
            var item = Selected;
            IsBusy = true;
            item.Status = "Downloading and checking…";
            try
            {
                var (installed, message) = await catalog.Install(item.Addon);
                item.Status = message;
                item.IsInstalled |= installed;
                InstalledSome |= installed;
                if (!installed && message.Contains("can't run here"))
                {
                    item.IsIncompatible = true;
                    checks[item.Addon.AddonId] = message.Substring(message.IndexOf("can't run here: ", StringComparison.Ordinal) + "can't run here: ".Length);
                    SaveChecks();
                }
                else if (installed)
                {
                    checks.Remove(item.Addon.AddonId);
                    item.IsIncompatible = false;
                    SaveChecks();
                }
            }
            catch (Exception e)
            {
                LogManager.GetLogger().Error(e, $"Failed to install add-on {item.Name}");
                item.Status = $"Couldn't install {item.Name}: {e.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void SaveChecks()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ChecksFile));
                File.WriteAllText(ChecksFile, JsonSerializer.Serialize(checks));
            }
            catch (IOException e)
            {
                LogManager.GetLogger().Warn($"Failed to save the add-on checks: {e.Message}");
            }
        }
    }
}
