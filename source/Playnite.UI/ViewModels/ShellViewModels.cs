using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Playnite.Common;
using Playnite.SDK;
using Playnite.SDK.Events;
using System;
using System.Collections.Generic;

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
    }

    public partial class DesktopViewModel : ObservableObject
    {
        private readonly IAppShell shell;

        public LibraryViewModel Library { get; }

        public DesktopViewModel(LibraryViewModel library, IAppShell shell)
        {
            Library = library;
            this.shell = shell;
        }

        [RelayCommand]
        private void OpenFullscreen() => shell.SwitchToFullscreen();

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

        public FullscreenViewModel(LibraryViewModel library, IAppShell shell)
        {
            Library = library;
            this.shell = shell;
            MenuItems = new List<FullscreenMenuItem>
            {
                new(ResourceProvider.GetString(LOC.BackToDesktopMode), new RelayCommand(shell.SwitchToDesktop)),
                new(ResourceProvider.GetString(LOC.MenuReloadLibrary), library.UpdateLibraryCommand),
                new(ResourceProvider.GetString(LOC.ExitAppLabel), new RelayCommand(shell.Exit)),
                new(ResourceProvider.GetString(LOC.MenuSuspendSystem), new RelayCommand(() => Computer.Sleep())),
                new(ResourceProvider.GetString(LOC.MenuRestartSystem), new RelayCommand(Computer.Restart)),
                new(ResourceProvider.GetString(LOC.MenuShutdownSystem), new RelayCommand(Computer.Shutdown)),
            };
        }

        /// <summary>Handles a navigation input from controller or keyboard. Returns true if used.</summary>
        public bool HandleInput(ControllerInput input)
        {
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
