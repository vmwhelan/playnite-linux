using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Playnite.SDK.Events;
using Playnite.UI.ViewModels;
using System.ComponentModel;

namespace Playnite.UI.Views
{
    public partial class FullscreenWindow : Window
    {
        private LibraryViewModel library;

        public FullscreenWindow()
        {
            InitializeComponent();
            AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
            DataContextChanged += (_, _) =>
            {
                if (library != null)
                {
                    library.PropertyChanged -= OnLibraryChanged;
                }

                if (Model != null)
                {
                    Model.PropertyChanged -= OnModelChanged;
                    Model.PropertyChanged += OnModelChanged;
                }

                library = Model?.Library;
                if (library != null)
                {
                    library.PropertyChanged += OnLibraryChanged;
                }
            };
            Opened += (_, _) => ScrollToSelection();
        }

        private FullscreenViewModel Model => DataContext as FullscreenViewModel;

        private void OnModelChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(FullscreenViewModel.SelectedSetting) && Model.SelectedSetting != null)
            {
                SettingsList.ScrollIntoView(Model.SelectedSetting);
            }
        }

        private void OnLibraryChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(LibraryViewModel.SelectedGame))
            {
                ScrollToSelection();
            }
        }

        private void ScrollToSelection()
        {
            if (library?.SelectedGame != null)
            {
                CoverRow.ScrollIntoView(library.SelectedGame);
            }
        }

        /// <summary>The keyboard drives the same actions as a controller.</summary>
        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            var input = e.Key switch
            {
                Key.Left => ControllerInput.DPadLeft,
                Key.Right => ControllerInput.DPadRight,
                Key.Up => ControllerInput.DPadUp,
                Key.Down => ControllerInput.DPadDown,
                Key.Enter or Key.Space => ControllerInput.A,
                Key.Escape or Key.Back => ControllerInput.B,
                Key.Y => ControllerInput.Y,
                Key.X => ControllerInput.X,
                Key.PageUp => ControllerInput.LeftShoulder,
                Key.PageDown => ControllerInput.RightShoulder,
                Key.F1 or Key.Tab => ControllerInput.Start,
                _ => ControllerInput.None
            };

            if (input != ControllerInput.None && Model?.HandleInput(input) == true)
            {
                e.Handled = true;
            }
        }

        private void OnTileLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is Control { DataContext: GameViewModel game })
            {
                game.EnsureCover();
            }
        }
    }
}
