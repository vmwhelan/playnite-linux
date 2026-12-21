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

    public record FullscreenMenuItem(string Title, IRelayCommand Command);

    public partial class FullscreenViewModel : ObservableObject, IDisposable
    {
        private readonly IAppShell shell;

        public LibraryViewModel Library { get; }
        public ObservableTime Clock { get; } = new ObservableTime();
        public ObservablePowerStatus Power { get; } = new ObservablePowerStatus();
        public List<FullscreenMenuItem> MenuItems { get; }

        [ObservableProperty]
        private bool isMenuOpen;

        [ObservableProperty]
        private FullscreenMenuItem selectedMenuItem;

        [ObservableProperty]
        private SettingsViewModel settings;

        [ObservableProperty]
        private bool isSettingsOpen;

        [ObservableProperty]
        private ChoiceSetting selectedSetting;

        public FullscreenViewModel(LibraryViewModel library, IAppShell shell)
        {
            Library = library;
            this.shell = shell;
            MenuItems = new List<FullscreenMenuItem>
            {
                new(ResourceProvider.GetString(LOC.BackToDesktopMode), new RelayCommand(shell.SwitchToDesktop)),
                new(ResourceProvider.GetString(LOC.MenuReloadLibrary), library.UpdateLibraryCommand),
                new(ResourceProvider.GetString(LOC.SettingsLabel), new RelayCommand(OpenSettings)),
                new(ResourceProvider.GetString(LOC.ExitAppLabel), new RelayCommand(shell.Exit)),
                new(ResourceProvider.GetString(LOC.MenuSuspendSystem), new RelayCommand(() => Computer.Sleep())),
                new(ResourceProvider.GetString(LOC.MenuRestartSystem), new RelayCommand(Computer.Restart)),
                new(ResourceProvider.GetString(LOC.MenuShutdownSystem), new RelayCommand(Computer.Shutdown)),
            };
        }

        public void OpenSettings()
        {
            Settings = shell.CreateSettings();
            SelectedSetting = Settings.Items[0];
            IsSettingsOpen = true;
        }

        public void CloseSettings()
        {
            IsSettingsOpen = false;
            Settings?.Save();
        }

        /// <summary>Handles a navigation input from controller or keyboard. Returns true if used.</summary>
        public bool HandleInput(ControllerInput input)
        {
            if (IsSettingsOpen)
            {
                var items = Settings.Items;
                var index = SelectedSetting == null ? 0 : items.ToList().IndexOf(SelectedSetting);
                switch (input)
                {
                    case ControllerInput.DPadUp:
                        SelectedSetting = items[Math.Max(0, index - 1)];
                        return true;
                    case ControllerInput.DPadDown:
                        SelectedSetting = items[Math.Min(items.Count - 1, index + 1)];
                        return true;
                    case ControllerInput.DPadLeft:
                        SelectedSetting?.Step(-1);
                        return true;
                    case ControllerInput.DPadRight:
                    case ControllerInput.A:
                        SelectedSetting?.Step(1);
                        return true;
                    case ControllerInput.B:
                    case ControllerInput.Start:
                    case ControllerInput.Guide:
                        CloseSettings();
                        return true;
                }

                return true;
            }

            if (IsMenuOpen)
            {
                var index = SelectedMenuItem == null ? 0 : MenuItems.IndexOf(SelectedMenuItem);
                switch (input)
                {
                    case ControllerInput.DPadUp:
                        SelectedMenuItem = MenuItems[Math.Max(0, index - 1)];
                        return true;
                    case ControllerInput.DPadDown:
                        SelectedMenuItem = MenuItems[Math.Min(MenuItems.Count - 1, index + 1)];
                        return true;
                    case ControllerInput.A:
                        IsMenuOpen = false;
                        SelectedMenuItem?.Command.Execute(null);
                        return true;
                    case ControllerInput.B:
                    case ControllerInput.Start:
                    case ControllerInput.Guide:
                        IsMenuOpen = false;
                        return true;
                }

                return false;
            }

            switch (input)
            {
                case ControllerInput.DPadLeft:
                    Library.MoveSelection(-1);
                    return true;
                case ControllerInput.DPadRight:
                    Library.MoveSelection(1);
                    return true;
                case ControllerInput.LeftShoulder:
                    Library.MoveSelection(-10);
                    return true;
                case ControllerInput.RightShoulder:
                    Library.MoveSelection(10);
                    return true;
                case ControllerInput.A:
                    Library.PlayCommand.Execute(null);
                    return true;
                case ControllerInput.Y:
                    Library.InstalledOnly = !Library.InstalledOnly;
                    return true;
                case ControllerInput.X:
                    if (Library.CancelLaunchCommand.CanExecute(null))
                    {
                        Library.CancelLaunchCommand.Execute(null);
                    }

                    return true;
                case ControllerInput.Start:
                case ControllerInput.Guide:
                case ControllerInput.B:
                    SelectedMenuItem = MenuItems[0];
                    IsMenuOpen = true;
                    return true;
            }

            return false;
        }

        public void Dispose()
        {
            Clock.Dispose();
            Power.Dispose();
        }
    }
}
