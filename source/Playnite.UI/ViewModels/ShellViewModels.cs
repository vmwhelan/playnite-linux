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
        }

        partial void OnViewTypeChanged(DesktopView value)
        {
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
