using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Playnite.Common;
using Playnite.SDK;
using Playnite.SDK.Events;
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

        /// <summary>Details (list + overview), Grid (covers) or List (table), as in upstream.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsDetailsView), nameof(IsGridView), nameof(IsListView))]
        private DesktopView viewType;

        [ObservableProperty]
        private bool isFilterPanelVisible;

        public bool IsDetailsView => ViewType == DesktopView.Details;
        public bool IsGridView => ViewType == DesktopView.Grid;
        public bool IsListView => ViewType == DesktopView.List;

        public DesktopViewModel(LibraryViewModel library, IAppShell shell, PlayniteSettings settings = null)
        {
            Library = library;
            this.shell = shell;
            this.settings = settings;
            viewType = settings?.ViewSettings.GamesViewType ?? DesktopView.Details;
            isFilterPanelVisible = settings?.FilterPanelVisible ?? false;
            if (settings != null)
            {
                // Live preview while the settings window is open.
                settings.PropertyChanged += (_, _) => ApplySettings();
            }

            ApplySettings();
        }

        private PlayniteSettings Settings => settings ?? defaults;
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

        public SettingsViewModel CreateSettings() => shell.CreateSettings();

        [RelayCommand]
        private void Exit() => shell.Exit();
    }
}
