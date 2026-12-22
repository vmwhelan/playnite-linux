using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Playnite.SDK.Events;
using Playnite.UI.ViewModels;
using System;
using System.ComponentModel;

namespace Playnite.UI.Views
{
    public partial class FullscreenWindow : Window
    {
        private FullscreenViewModel model;
        private LibraryViewModel library;

        public FullscreenWindow()
        {
            InitializeComponent();
            AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
            AddHandler(TextInputEvent, OnTextInput, RoutingStrategies.Tunnel);
            DataContextChanged += (_, _) => Attach(DataContext as FullscreenViewModel);
            GameGrid.SizeChanged += (_, _) => UpdateTileSize();
            Opened += (_, _) =>
            {
                UpdateTileSize();
                ScrollToSelection();
                // Arrows, Enter and F11 need keyboard focus: ask again once the window is mapped (a request made
                // while it was still being shown can be ignored), and focus the window itself so keys have a target.
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    Activate();
                    Focus();
                }, Avalonia.Threading.DispatcherPriority.Background);
            };
        }

        private void Attach(FullscreenViewModel newModel)
        {
            if (model != null)
            {
                model.PropertyChanged -= OnModelChanged;
                model.ScrollDetailsRequested -= OnScrollDetails;
            }

            if (library != null)
            {
                library.PropertyChanged -= OnLibraryChanged;
            }

            model = newModel;
            library = newModel?.Library;
            if (model != null)
            {
                model.PropertyChanged += OnModelChanged;
                model.ScrollDetailsRequested += OnScrollDetails;
            }

            if (library != null)
            {
                library.PropertyChanged += OnLibraryChanged;
            }
        }

        /// <summary>Columns × Rows tiles fill the grid area, as in upstream's tile panel.</summary>
        private void UpdateTileSize()
        {
            if (model == null || GameGrid.Bounds.Width <= 0)
            {
                return;
            }

            // Upstream: a row is the height / (rows + ½), tiles take the cover's shape, as many
            // columns as fit are centered, and a quarter row is left above the first row.
            var size = GameGrid.Bounds;
            var rowHeight = Math.Floor(size.Height / (model.Rows + 0.5));
            var titleSpace = model.ShowGameTitles ? 28 : 0;
            var coverHeight = rowHeight - 14 - titleSpace;
            var tileWidth = Math.Floor(coverHeight * model.CoverAspect) + 20;
            var columns = Math.Max(1, (int)Math.Floor((size.Width - 8) / tileWidth));
            var side = Math.Floor((size.Width - columns * tileWidth) / 2);
            model.CoverHeight = coverHeight;
            model.TileWidth = tileWidth;
            model.TileHeight = rowHeight;
            model.Columns = columns;
            model.DetailsCoverHeight = Math.Floor(Bounds.Height * 0.4);
            model.GridPadding = new Thickness(side, Math.Floor(rowHeight / 4), 0, Math.Floor(rowHeight / 4));
        }

        private void OnModelChanged(object sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(FullscreenViewModel.SelectedSetting) when model.SelectedSetting != null:
                    SettingsList.ScrollIntoView(model.SelectedSetting);
                    break;
                case nameof(FullscreenViewModel.SelectedNotification) when model.SelectedNotification != null:
                    NotificationsList.ScrollIntoView(model.SelectedNotification);
                    break;
                case nameof(FullscreenViewModel.SelectedFilterItem) when model.SelectedFilterItem != null:
                    FilterList.ScrollIntoView(model.SelectedFilterItem);
                    break;
                case "" or null or nameof(FullscreenViewModel.Rows):
                    UpdateTileSize();
                    break;
                case nameof(FullscreenViewModel.Overlay) when model.IsDetailsOpen:
                    DetailsScroll.Offset = new Vector(0, 0);
                    break;
            }
        }

        private void OnLibraryChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(LibraryViewModel.SelectedGame))
            {
                ScrollToSelection();
                DetailsScroll.Offset = new Vector(0, 0);
            }
        }

        private void ScrollToSelection()
        {
            if (library?.SelectedGame != null)
            {
                GameGrid.ScrollIntoView(library.SelectedGame);
            }
        }

        private void OnScrollDetails(int direction)
        {
            DetailsScroll.Offset = new Vector(0, Math.Clamp(DetailsScroll.Offset.Y + direction * 120, 0, Math.Max(0, DetailsScroll.Extent.Height - DetailsScroll.Viewport.Height)));
        }

        /// <summary>Typing on a real keyboard while search is open.</summary>
        private void OnTextInput(object sender, TextInputEventArgs e)
        {
            if (model?.IsSearchOpen == true && !string.IsNullOrEmpty(e.Text) && !char.IsControl(e.Text[0]))
            {
                model.Keyboard.Type(e.Text);
                e.Handled = true;
            }
        }

        /// <summary>The keyboard drives the same actions as a controller.</summary>
        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (model == null)
            {
                return;
            }

            if (e.Key == Key.F11)
            {
                // After this key event: the switch closes this window.
                e.Handled = true;
                Avalonia.Threading.Dispatcher.UIThread.Post(model.BackToDesktop);
                return;
            }

            ControllerInput input;
            if (model.IsSearchOpen)
            {
                // Letters type; only navigation and editing keys are mapped.
                input = e.Key switch
                {
                    Key.Left => ControllerInput.DPadLeft,
                    Key.Right => ControllerInput.DPadRight,
                    Key.Up => ControllerInput.DPadUp,
                    Key.Down => ControllerInput.DPadDown,
                    Key.Enter or Key.Escape => ControllerInput.B,
                    Key.Back => ControllerInput.X,
                    _ => ControllerInput.None
                };
            }
            else
            {
                input = e.Key switch
                {
                    Key.Left => ControllerInput.DPadLeft,
                    Key.Right => ControllerInput.DPadRight,
                    Key.Up => ControllerInput.DPadUp,
                    Key.Down => ControllerInput.DPadDown,
                    Key.Enter => ControllerInput.A,
                    Key.Space or Key.X => ControllerInput.X,
                    Key.Escape or Key.Back => ControllerInput.B,
                    // Upstream's keys: Y search, F filters, R presets, F1 menu, F2/F3 previous/next preset.
                    Key.Y => ControllerInput.Y,
                    Key.F => ControllerInput.RightStick,
                    Key.R => ControllerInput.LeftStick,
                    Key.Apps or Key.M or Key.Tab => ControllerInput.Start,
                    Key.F1 => ControllerInput.Back,
                    Key.Q or Key.F2 => ControllerInput.LeftShoulder,
                    Key.E or Key.F3 => ControllerInput.RightShoulder,
                    Key.PageUp => ControllerInput.TriggerLeft,
                    Key.PageDown => ControllerInput.TriggerRight,
                    _ => ControllerInput.None
                };
            }

            if (input != ControllerInput.None && model.HandleInput(input))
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
