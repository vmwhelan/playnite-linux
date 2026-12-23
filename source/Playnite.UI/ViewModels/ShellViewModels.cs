using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Playnite.Common;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;

using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

using RelayCommand = CommunityToolkit.Mvvm.Input.RelayCommand;

namespace Playnite.UI.ViewModels
{
    /// <summary>Actions the windows ask the app to perform.</summary>
    public interface IAppShell
    {
        void SwitchToDesktop();
        void SwitchToFullscreen();
        void Exit();
        /// <summary>A settings editor over the live settings; call Save on it when done.</summary>
        SettingsViewModel CreateSettings();
    }

    public partial class DesktopViewModel : ObservableObject
    {
        private readonly IAppShell shell;
        private readonly PlayniteSettings settings;

        public LibraryViewModel Library { get; }

        private readonly Playnite.UI.Services.AddonHost addons;

        /// <summary>The session's add-ons (menus, sidebar, top panel); null when none are hosted (tests).</summary>
        public Playnite.UI.Services.AddonHost Addons
        {
            get => addons;
            init
            {
                addons = value;
                if (value != null)
                {
                    AddonSidebarItems = value.SidebarItems().Select(a => new AddonSidebarEntry(a, this)).ToList();
                    AddonTopPanelItems = value.TopPanelItems().Select(a => new AddonTopPanelEntry(a, value)).ToList();
                }
            }
        }

        public IReadOnlyList<AddonSidebarEntry> AddonSidebarItems { get; private set; } = Array.Empty<AddonSidebarEntry>();

        public IReadOnlyList<AddonTopPanelEntry> AddonTopPanelItems { get; private set; } = Array.Empty<AddonTopPanelEntry>();

        /// <summary>An add-on's view from the sidebar, in place of the library; null when none is open.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsLibraryVisible), nameof(IsAddonViewVisible))]
        private AddonSidebarEntry openAddonView;

        public bool IsAddonViewVisible => OpenAddonView != null;

        /// <summary>The open add-on view's control (made by the add-on when opened).</summary>
        [ObservableProperty]
        private Avalonia.Controls.Control addonViewContent;

        /// <summary>Opens an add-on's view (its Opened), closing the one open before (its Closed).</summary>
        public void OpenAddon(AddonSidebarEntry entry)
        {
            if (OpenAddonView == entry)
            {
                return;
            }

            CloseAddonView();
            Avalonia.Controls.Control content = null;
            addons?.RunAction(entry.Item.Title, () => content = entry.Item.Opened?.Invoke());
            if (content == null)
            {
                return;
            }

            IsStatisticsVisible = false;
            AddonViewContent = content;
            OpenAddonView = entry;
        }

        public void CloseAddonView()
        {
            var open = OpenAddonView;
            if (open == null)
            {
                return;
            }

            OpenAddonView = null;
            AddonViewContent = null;
            addons?.RunAction(open.Item.Title, () => open.Item.Closed?.Invoke());
        }

        /// <summary>Filter presets (filter panel).</summary>
        public FilterPresets Presets { get; }

        /// <summary>The list view's columns (shown, order, widths), kept in the settings.</summary>
        public ListColumns ListColumns { get; }

        /// <summary>Details (list + overview), Grid (covers) or List (table), as in upstream.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsDetailsView), nameof(IsGridView), nameof(IsListView))]
        private DesktopView viewType;

        [ObservableProperty]
        private bool isFilterPanelVisible;

        /// <summary>The statistics view (left sidebar) instead of the library.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsLibraryVisible))]
        private bool isStatisticsVisible;

        public bool IsLibraryVisible => !IsStatisticsVisible && OpenAddonView == null;

        /// <summary>Width of the Details view's game list (kept in the settings).</summary>
        /// <summary>Playnite draws the window frame, with its buttons in the top panel (unless the system title bar is chosen).</summary>
        public bool UseOwnTitleBar => settings?.Linux.UseSystemTitleBar != true;

        public double DetailsListWidth
        {
            get => Math.Clamp(settings?.Linux.DetailsListWidth ?? 300, 160, 900);
            set
            {
                if (settings != null)
                {
                    settings.Linux.DetailsListWidth = Math.Round(Math.Clamp(value, 160, 900));
                }
            }
        }

        private StatisticsViewModel statistics;

        public StatisticsViewModel Statistics => statistics ??= new StatisticsViewModel(Library);

        partial void OnIsStatisticsVisibleChanged(bool value)
        {
            if (value)
            {
                CloseAddonView();
                Statistics.Calculate();
                OnPropertyChanged(nameof(Statistics));
            }
        }

        [RelayCommand]
        private void ShowLibraryView()
        {
            IsStatisticsVisible = false;
            CloseAddonView();
        }

        [RelayCommand]
        private void ShowStatisticsView() => IsStatisticsVisible = true;

        /// <summary>From the statistics: back to the library with that game selected.</summary>
        public void ShowGame(GameViewModel game)
        {
            IsStatisticsVisible = false;
            Library.Reveal(game);
        }

        /// <summary>Upstream's explorer panel: browse by one field (library, platform, genre...).</summary>
        [ObservableProperty]
        private bool isExplorerVisible;

        [ObservableProperty]
        private FilterGroup explorerGroup;

        partial void OnIsExplorerVisibleChanged(bool value)
        {
            if (settings != null)
            {
                settings.ExplorerPanelVisible = value;
            }
        }

        partial void OnExplorerGroupChanged(FilterGroup oldValue, FilterGroup newValue)
        {
            // The explorer shows one field at a time; leaving a field drops its selection.
            oldValue?.Clear();
            Library.Refresh();
        }

        /// <summary>Shows only the games with this value (null: all).</summary>
        public void ExplorerSelect(FilterOption option)
        {
            var group = ExplorerGroup;
            if (group == null)
            {
                return;
            }

            group.Clear();
            if (option != null)
            {
                option.IsChecked = true;
            }
            else
            {
                Library.Refresh();
            }
        }

        /// <summary>Persisted group-by.</summary>
        private void OnLibraryGroupingChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(LibraryViewModel.GroupBy) && settings != null)
            {
                settings.ViewSettings.GroupingOrder = Library.GroupBy;
            }
        }

        public bool IsDetailsView => ViewType == DesktopView.Details;
        public bool IsGridView => ViewType == DesktopView.Grid;
        public bool IsListView => ViewType == DesktopView.List;

        public DesktopViewModel(LibraryViewModel library, IAppShell shell, PlayniteSettings settings = null)
        {
            Library = library;
            this.shell = shell;
            this.settings = settings;
            viewType = settings?.ViewSettings.GamesViewType ?? DesktopView.Details;
            ListColumns = new ListColumns(settings?.ViewSettings);
            Presets = new FilterPresets(library.Database, library, settings);
            isFilterPanelVisible = settings?.FilterPanelVisible ?? false;
            isExplorerVisible = settings?.ExplorerPanelVisible ?? false;
            explorerGroup = library.Filters.Groups.FirstOrDefault();
            library.GroupBy = settings?.ViewSettings.GroupingOrder ?? GroupableField.None;
            library.PropertyChanged += OnLibraryGroupingChanged;
            if (settings != null)
            {
                // Live preview while the settings window is open.
                settings.PropertyChanged += (_, _) => ApplySettings();
            }

            ApplySettings();
        }

        private PlayniteSettings Settings => settings ?? defaults;

        /// <summary>The app settings (defaults in tests), for windows opened from the desktop.</summary>
        public PlayniteSettings AppSettings => Settings;

        /// <summary>Library › Download Metadata…: the window's model for the games here now.</summary>
        public DownloadMetadataViewModel CreateMetadataDownload() => new DownloadMetadataViewModel(Settings,
            Library.Metadata?.AllSources ?? (IReadOnlyList<Playnite.Metadata.IMetadataSource>)Array.Empty<Playnite.Metadata.IMetadataSource>(),
            Library.AllGames.Count, Library.Games.Count, Library.SelectedGames.Count > 0 ? Library.SelectedGames.Count : Library.SelectedGame == null ? 0 : 1);

        /// <summary>Starts the download the window chose, and keeps its choices.</summary>
        public System.Threading.Tasks.Task StartMetadataDownload(DownloadMetadataViewModel model, Playnite.Metadata.MetadataDownloadOptions options)
        {
            if (settings != null)
            {
                settings.SaveSettings();
            }

            return Library.DownloadMetadataFor(Library.GamesFor(model.GamesChoice), options);
        }
        private static readonly PlayniteSettings defaults = new PlayniteSettings();

        // Settings › Appearance › Background
        public bool ShowBackdrop => Settings.ShowBackgroundImageOnWindow && (!IsGridView || Settings.ShowBackImageOnGridView);
        public double BackdropBlur => Settings.BlurWindowBackgroundImage ? Settings.BackgroundImageBlurAmount * 0.4 : 0;
        public double BackdropOpacity => Settings.DarkenWindowBackgroundImage ? Math.Clamp(1 - Settings.BackgroundImageDarkAmount, 0.05, 1) : 0.9;

        // Settings › Appearance › Grid View
        public double GridTileWidth => Math.Clamp(Settings.GridItemWidth, 60, 600);
        public double GridCoverHeight => Math.Round(GridTileWidth * Math.Max(1, Settings.GridItemHeightRatio) / Math.Max(1, Settings.GridItemWidthRatio));
        public Avalonia.Thickness GridItemMargin => new Avalonia.Thickness(Math.Clamp(Settings.GridItemSpacing, 0, 60) / 2.0);
        public bool ShowGridNames => Settings.ShowNamesUnderCovers;
        public bool ShowNameOnEmptyCover => Settings.ShowNameEmptyCover;
        public bool DarkenUninstalled => Settings.DarkenUninstalledGamesGrid;
        public Avalonia.Media.IBrush GridItemBackground => Settings.ShowGridItemBackground
            ? new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#40151E3D"))
            : Avalonia.Media.Brushes.Transparent;

        /// <summary>Re-reads appearance settings (after the settings window, or live while it is open).</summary>
        public void ApplySettings()
        {
            GameViewModel.Visibility = Settings.DetailsVisibility ?? new DetailsVisibilitySettings();
            OnPropertyChanged(nameof(ShowBackdrop));
            OnPropertyChanged(nameof(BackdropBlur));
            OnPropertyChanged(nameof(BackdropOpacity));
            OnPropertyChanged(nameof(GridTileWidth));
            OnPropertyChanged(nameof(GridCoverHeight));
            OnPropertyChanged(nameof(GridItemMargin));
            OnPropertyChanged(nameof(ShowGridNames));
            OnPropertyChanged(nameof(ShowNameOnEmptyCover));
            OnPropertyChanged(nameof(DarkenUninstalled));
            OnPropertyChanged(nameof(GridItemBackground));
        }

        /// <summary>After the settings window closes: details fields may have changed too.</summary>
        public void SettingsClosed()
        {
            ApplySettings();
            foreach (var game in Library.Games)
            {
                game.RefreshAll();
            }
        }

        partial void OnViewTypeChanged(DesktopView value)
        {
            // Another view's list: a multiple selection doesn't carry over.
            Library.SelectedGames = Library.SelectedGame == null ? Array.Empty<GameViewModel>() : new[] { Library.SelectedGame };
            OnPropertyChanged(nameof(ShowBackdrop));
            if (settings != null)
            {
                settings.ViewSettings.GamesViewType = value;
            }
        }

        partial void OnIsFilterPanelVisibleChanged(bool value)
        {
            if (settings != null)
            {
                settings.FilterPanelVisible = value;
            }
        }

        [RelayCommand]
        private void ShowDetails() => ViewType = DesktopView.Details;

        [RelayCommand]
        private void ShowGrid() => ViewType = DesktopView.Grid;

        [RelayCommand]
        private void ShowList() => ViewType = DesktopView.List;

        [RelayCommand]
        private void OpenFullscreen() => shell.SwitchToFullscreen();

        /// <summary>Gamescope is installed and Playnite isn't in it already.</summary>
        public bool CanStartGamescopeSession { get; } = Playnite.Linux.Gamescope.IsInstalled && !Playnite.Linux.Gamescope.IsInside;

        /// <summary>Fullscreen mode in gamescope: its Playnite takes over from this one.</summary>
        [RelayCommand]
        private void StartGamescopeSession() => Playnite.UI.Services.GamescopeSession.StartFromDesktop();

        public SettingsViewModel CreateSettings() => shell.CreateSettings();

        [RelayCommand]
        private void Exit() => shell.Exit();

        /// <summary>Upstream's "Pick a Random Game" (F6).</summary>
        [RelayCommand]
        private void PickRandomGame()
        {
            if (Library.Games.Count > 0)
            {
                Library.SelectedGame = Library.Games[Random.Shared.Next(Library.Games.Count)];
            }
        }
    }

    /// <summary>An add-on's sidebar item: a button (Activated) or a view it opens in place of the library.</summary>
    public partial class AddonSidebarEntry : ObservableObject
    {
        private readonly DesktopViewModel desktop;

        public Playnite.SDK.Plugins.SidebarItem Item { get; }

        public AddonSidebarEntry(Playnite.SDK.Plugins.SidebarItem item, DesktopViewModel desktop)
        {
            Item = item;
            this.desktop = desktop;
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(item.ProgressValue) or nameof(item.ProgressMaximum))
                {
                    OnPropertyChanged(nameof(ShowProgress));
                }
            };
            desktop.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(DesktopViewModel.OpenAddonView))
                {
                    OnPropertyChanged(nameof(IsOpen));
                }
            };
        }

        public bool IsView => Item.Type == Playnite.SDK.Plugins.SiderbarItemType.View;

        /// <summary>The item reports progress (upstream shows a bar under its icon).</summary>
        public bool ShowProgress => Item.ProgressValue > 0 && Item.ProgressMaximum > 0;

        public bool IsOpen => desktop.OpenAddonView == this;

        public Avalonia.Controls.Control Icon => Playnite.UI.Views.AddonIcons.Create(Item.Icon, Item.Title, 22);

        [RelayCommand]
        private void Activate()
        {
            if (IsView)
            {
                desktop.OpenAddon(this);
            }
            else
            {
                desktop.Addons?.RunAction(Item.Title, () => Item.Activated?.Invoke());
            }

            OnPropertyChanged(nameof(IsOpen));
        }
    }

    /// <summary>An add-on's top panel button.</summary>
    public partial class AddonTopPanelEntry : ObservableObject
    {
        private readonly Playnite.UI.Services.AddonHost addons;

        public Playnite.SDK.Plugins.TopPanelItem Item { get; }

        public AddonTopPanelEntry(Playnite.SDK.Plugins.TopPanelItem item, Playnite.UI.Services.AddonHost addons)
        {
            Item = item;
            this.addons = addons;
        }

        public Avalonia.Controls.Control Icon => Playnite.UI.Views.AddonIcons.Create(Item.Icon, Item.Title, 16);

        [RelayCommand]
        private void Activate() => addons.RunAction(Item.Title, () => Item.Activated?.Invoke());
    }
}
