using Avalonia;
using Avalonia.Layout;
using Avalonia.Media;
using Playnite.Common;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Playnite.UI.ViewModels;
using System;
using System.Threading.Tasks;
using System.Linq;

namespace Playnite.UI.Views
{
    public partial class DesktopWindow : Window
    {
        public DesktopWindow()
        {
            InitializeComponent();
            foreach (var list in new[] { GameGrid, DetailsList, GameTable })
            {
                list.DoubleTapped += (_, e) =>
                {
                    if ((e.Source as Control)?.FindAncestorOfType<ListBoxItem>(true)?.DataContext is GameViewModel)
                    {
                        Model?.Library.PlayCommand.Execute(null);
                    }
                };
                list.KeyDown += OnListKeyDown;
                list.ContextRequested += OnListContextRequested;
                // Group header rows look like headers and can't stay selected.
                list.ContainerPrepared += (_, e) =>
                    e.Container.Classes.Set("groupheader", e.Container.DataContext is GameGroupHeader || list.Items.Count > e.Index && list.Items[e.Index] is GameGroupHeader);
                list.SelectionChanged += OnListSelectionChanged;
                // Group headers fold on the press itself, before the list selects the row or anything moves
                // under the pointer (a Click needs press and release on the same, unmoved button).
                list.AddHandler(PointerPressedEvent, OnGroupHeaderPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            }

            KeyDown += (_, e) =>
            {
                if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control)
                {
                    SearchBox.Focus();
                    e.Handled = true;
                }
                else if (e.Key == Key.F11)
                {
                    Model?.OpenFullscreenCommand.Execute(null);
                    e.Handled = true;
                }
                else if (e.Key == Key.F5)
                {
                    Model?.Library.UpdateLibraryCommand.Execute(null);
                    e.Handled = true;
                }
                else if (e.Key == Key.F4)
                {
                    OnSettings(null, null);
                    e.Handled = true;
                }
                else if (e.Key == Key.F6)
                {
                    Model?.PickRandomGameCommand.Execute(null);
                    e.Handled = true;
                }
                else if (e.Key == Key.Q && e.KeyModifiers == KeyModifiers.Alt)
                {
                    Model?.ExitCommand.Execute(null);
                    e.Handled = true;
                }
                else if (e.Key == Key.Q && e.KeyModifiers == KeyModifiers.Control)
                {
                    OnAddEmulated(null, null);
                    e.Handled = true;
                }
                else if (e.Key == Key.Insert)
                {
                    OnAddGame(null, null);
                    e.Handled = true;
                }
            };
        }

        private DesktopViewModel Model => DataContext as DesktopViewModel;

        /// <summary>Keyboard selection landing on a group header moves on to the nearest game.</summary>
        private void OnListSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (sender is not ListBox list || list.SelectedItem is not GameGroupHeader || Model == null)
            {
                return;
            }

            var items = list.Items.Cast<object>().ToList();
            var index = list.SelectedIndex;
            var previous = e.RemovedItems.OfType<GameViewModel>().FirstOrDefault();
            var goingUp = previous != null && items.IndexOf(previous) > index;
            var next = goingUp
                ? items.Take(index).OfType<GameViewModel>().LastOrDefault() ?? items.Skip(index).OfType<GameViewModel>().FirstOrDefault()
                : items.Skip(index).OfType<GameViewModel>().FirstOrDefault() ?? items.Take(index).OfType<GameViewModel>().LastOrDefault();
            list.SelectedItem = next ?? previous;
        }

        private void OnGroupHeaderPressed(object sender, PointerPressedEventArgs e)
        {
            if (sender is Control list && e.GetCurrentPoint(list).Properties.IsLeftButtonPressed
                && (e.Source as Control)?.FindAncestorOfType<Button>(true) is Button button
                && button.Classes.Contains("groupheader") && button.DataContext is GameGroupHeader header)
            {
                e.Handled = true;
                Model?.Library.ToggleGroup(header);
            }
        }

        /// <summary>Keyboard (Enter/Space on a focused header); mouse presses are handled above.</summary>
        private void OnGroupHeader(object sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is GameGroupHeader header)
            {
                Model?.Library.ToggleGroup(header);
            }
        }

        private void OnExplorerAll(object sender, RoutedEventArgs e) => Model?.ExplorerSelect(null);

        private void OnExplorerItem(object sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is FilterOption option)
            {
                Model?.ExplorerSelect(option);
            }
        }

        private void OnListKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Enter:
                    Model?.Library.PlayCommand.Execute(null);
                    e.Handled = true;
                    break;
                case Key.Delete:
                    Remove(Model?.Library.SelectedGame);
                    e.Handled = true;
                    break;
                case Key.F2:
                case Key.F3: // upstream's Edit key
                    Edit(Model?.Library.SelectedGame);
                    e.Handled = true;
                    break;
            }
        }

        private void OnListContextRequested(object sender, ContextRequestedEventArgs e)
        {
            var item = (e.Source as Control)?.FindAncestorOfType<ListBoxItem>(true);
            if (item?.DataContext is GameViewModel game)
            {
                Model.Library.SelectedGame = game;
                ShowGameMenu(game, item);
                e.Handled = true;
            }
        }

        // Covers load when their tile is first realized, not all at startup.
        private void OnTileLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is Control { DataContext: GameViewModel game })
            {
                game.EnsureCover();
            }
        }

        /// <summary>The game menu (right-click, or "More" in the overview), as in upstream.</summary>
        public void ShowGameMenu(GameViewModel game, Control anchor)
        {
            var library = Model?.Library;
            if (library == null || game == null)
            {
                return;
            }

            library.SelectedGame = game;
            var items = new System.Collections.Generic.List<Control>();
            Control Icon(string glyph, IBrush brush = null) => glyph == null ? null : new TextBlock
            {
                Text = glyph,
                FontFamily = (FontFamily)this.FindResource("IcoFont"),
                FontSize = 15,
                Foreground = brush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            MenuItem Item(string header, Action action, string glyph = null, string gesture = null, IBrush iconBrush = null)
            {
                var item = new MenuItem { Header = header, Icon = Icon(glyph, iconBrush) };
                if (gesture != null)
                {
                    item.InputGesture = KeyGesture.Parse(gesture);
                }

                if (action != null)
                {
                    item.Click += (_, _) => action();
                }

                return item;
            }

            // Upstream's game menu: play, links and files, then the library actions.
            if (library.CanPlaySelected)
            {
                items.Add(Item(game.PrimaryActionText, () => library.PlayCommand.Execute(null), game.IsInstalled ? "\uec74" : "\uef08", "Enter"));
            }

            if (game.CanStopTracking)
            {
                items.Add(Item(game.StopText, () => library.CancelLaunchCommand.Execute(null)));
            }

            if (game.Links.Count > 0)
            {
                var links = Item("Links", null, "\uef71");
                foreach (var link in game.Links)
                {
                    var url = link.Url;
                    links.Items.Add(Item(link.Name.IsNullOrWhiteSpace() ? url : link.Name, () => ProcessStarter.StartUrl(url)));
                }

                items.Add(links);
            }

            items.Add(new Separator());
            if (game.IsInstalled && !game.Game.InstallDirectory.IsNullOrWhiteSpace())
            {
                var folder = game.Game.InstallDirectory;
                items.Add(Item("Open Installation Location", () => ProcessStarter.StartUrl(folder), "\uec5b"));
            }

            items.Add(Item("Create Desktop Shortcut", () => library.CreateDesktopShortcut(game), "\uef20"));
            if (game.IsInstalled && !game.Game.InstallDirectory.IsNullOrWhiteSpace())
            {
                items.Add(Item("Calculate install size", () => _ = library.CalculateInstallSize(game), "\uef43"));
            }

            if (!game.Game.Manual.IsNullOrWhiteSpace())
            {
                var manual = game.Game.Manual;
                items.Add(Item("Open Manual", () => ProcessStarter.StartUrl(manual), "\uead1"));
            }

            items.Add(new Separator());
            items.Add(Item(game.IsFavorite ? "Remove from Favorites" : "Add to Favorites", () => library.SetFavorite(game, !game.IsFavorite),
                "\uef25", iconBrush: game.IsFavorite ? null : Brushes.Yellow));
            items.Add(Item(game.IsHidden ? "Unhide this game" : "Hide this game", () => library.SetHidden(game, !game.IsHidden), game.IsHidden ? "\uef21" : "\uef22"));
            items.Add(Item("Edit…", () => Edit(game), "\ueded", "F3"));
            items.Add(Item("Set Category…", () => SetCategories(game)));
            var statuses = Item("Set Completion Status", null);
            foreach (var status in library.Database.CompletionStatuses.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var id = status.Id;
                var item = Item(status.Name, () => library.SetCompletionStatus(game, game.Game.CompletionStatusId == id ? Guid.Empty : id));
                item.ToggleType = MenuItemToggleType.Radio;
                item.IsChecked = game.Game.CompletionStatusId == id;
                statuses.Items.Add(item);
            }

            if (statuses.Items.Count > 0)
            {
                items.Add(statuses);
            }

            if (library.Metadata != null)
            {
                var download = Item("Download Metadata", () => _ = library.DownloadMetadataForGame(game), "\uefd1");
                download.IsEnabled = !library.IsDownloadingMetadata;
                items.Add(download);
            }

            items.Add(new Separator());
            items.Add(Item("Remove", () => Remove(game), "\uec53", "Delete", Brushes.OrangeRed));
            if (library.CanUninstallGame(game))
            {
                items.Add(Item("Uninstall", () => Uninstall(game)));
            }

            var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            foreach (var item in items)
            {
                flyout.Items.Add(item);
            }

            flyout.ShowAt(anchor);
        }

        private void OnStopMetadata(object sender, RoutedEventArgs e) => Model?.Library.CancelMetadataDownload();

        /// <summary>Right-click anywhere on the header strip, past the last column too, chooses columns.</summary>
        private void OnTableHeaderContext(object sender, ContextRequestedEventArgs e)
        {
            TableHeader.ShowColumnMenu(sender as Control ?? TableHeader);
            e.Handled = true;
        }

        private void OnDetailsSplitterDragged(object sender, Avalonia.Input.VectorEventArgs e)
        {
            if (Model != null)
            {
                Model.DetailsListWidth = DetailsGrid.ColumnDefinitions[0].ActualWidth;
                DetailsGrid.ColumnDefinitions[0].Width = new GridLength(Model.DetailsListWidth);
            }
        }

        private const string MaximizeData = "M0.5,0.5 L9.5,0.5 L9.5,9.5 L0.5,9.5 Z";
        private const string RestoreData = "M2.5,0.5 L9.5,0.5 L9.5,7.5 M0.5,2.5 L7.5,2.5 L7.5,9.5 L0.5,9.5 Z";

        private bool ownFrame;

        /// <summary>
        /// Upstream's main window has no system title bar: the window buttons sit in the top panel,
        /// the panel moves the window, and a thin border with resize edges replaces the system frame.
        /// </summary>
        private void ApplyTitleBar(bool own)
        {
            ownFrame = own;
            WindowDecorations = own ? WindowDecorations.None : WindowDecorations.Full;
            UpdateCaptionButtons();
        }

        private void UpdateCaptionButtons()
        {
            var maximized = WindowState == WindowState.Maximized || WindowState == WindowState.FullScreen;
            CaptionButtons.IsVisible = ownFrame;
            FrameBorder.IsVisible = ownFrame && !maximized;
            ResizeEdges.IsVisible = ownFrame && !maximized && CanResize;
            MaximizeGlyph.Data = Geometry.Parse(maximized ? RestoreData : MaximizeData);
            ToolTip.SetTip(MaximizeButton, maximized ? "Restore" : "Maximize");
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == WindowStateProperty && CaptionButtons != null)
            {
                UpdateCaptionButtons();
            }
        }

        private void OnResizeEdgePressed(object sender, PointerPressedEventArgs e)
        {
            if (sender is Control { Tag: string edge } && Enum.TryParse<WindowEdge>(edge, out var windowEdge)
                && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                BeginResizeDrag(windowEdge, e);
                e.Handled = true;
            }
        }

        private void OnTopBarPressed(object sender, PointerPressedEventArgs e)
        {
            // Only the empty part of the panel moves the window; its buttons and search box work as usual.
            if (ownFrame && e.Source is Visual source && IsDragSurface(source)
                && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.ClickCount == 1)
            {
                BeginMoveDrag(e);
            }
        }

        private void OnTopBarDoubleTapped(object sender, TappedEventArgs e)
        {
            if (ownFrame && e.Source is Visual source && IsDragSurface(source))
            {
                ToggleMaximized();
            }
        }

        private bool IsDragSurface(Visual source) =>
            source == TopBar || (source is Panel && source.FindAncestorOfType<Button>() == null && source.FindAncestorOfType<TextBox>() == null);

        private void ToggleMaximized() =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

        private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        private void OnMaximize(object sender, RoutedEventArgs e) => ToggleMaximized();
        private void OnCloseWindow(object sender, RoutedEventArgs e) => Close();

        protected override void OnDataContextChanged(EventArgs e)
        {
            base.OnDataContextChanged(e);
            if (Model != null)
            {
                ApplyTitleBar(Model.UseOwnTitleBar);
                DetailsGrid.ColumnDefinitions[0].Width = new GridLength(Model.DetailsListWidth);
                DetailsGrid.ColumnDefinitions[0].MinWidth = 160;
                DetailsGrid.ColumnDefinitions[0].MaxWidth = 900;
            }
        }

        /// <summary>Rows span the window even when the columns are narrower (selection, hover).</summary>
        private void OnTableScrollerSize(object sender, SizeChangedEventArgs e) =>
            TablePanel.MinWidth = Math.Max(0, e.NewSize.Width - TablePanel.Margin.Left - 1);

        private async void SetCategories(GameViewModel game)
        {
            var library = Model?.Library;
            if (library == null || game == null)
            {
                return;
            }

            var chosen = await CategoryDialog.Show(this, library.Database, game.Game.CategoryIds ?? new System.Collections.Generic.List<Guid>());
            if (chosen != null)
            {
                library.SetCategories(game, chosen);
            }
        }

        private void Edit(GameViewModel game)
        {
            if (game != null)
            {
                EditById(game.Id);
            }
        }

        private async void EditById(Guid gameId) => await EditAndWait(gameId);

        /// <summary>Opens the editor; true when it was saved.</summary>
        private async Task<bool> EditAndWait(Guid gameId)
        {
            var editor = Model?.Library.CreateEditor(gameId);
            return editor != null && await new EditGameWindow { DataContext = editor, Metadata = Model.Library.Metadata }.ShowDialog<bool>(this);
        }

        private async void Uninstall(GameViewModel game)
        {
            if (game == null || Model?.Library.CanUninstallGame(game) != true)
            {
                return;
            }

            var choice = await MessageDialog.Show(this, "Uninstall game?",
                $"Ask {game.Source} to uninstall {game.Name}? {game.Source} asks you to confirm and deletes the game's files. It stays in your library as not installed.",
                "Uninstall", "Cancel");
            if (choice == 0)
            {
                Model.Library.SelectedGame = game;
                Model.Library.UninstallCommand.Execute(null);
            }
        }

        private async void Remove(GameViewModel game)
        {
            if (game == null)
            {
                return;
            }

            int choice;
            if (game.IsLibraryGame)
            {
                choice = await MessageDialog.Show(this, "Remove game?",
                    $"Remove {game.Name} from the library? It stays installed in {game.Source}. " +
                    "Unless you keep it out of future updates, the next library update adds it back.",
                    "Remove and keep out", "Remove", "Cancel");
                if (choice == 0 || choice == 1)
                {
                    Model.Library.RemoveGame(game, excludeFromImport: choice == 0);
                }
            }
            else
            {
                choice = await MessageDialog.Show(this, "Remove game?",
                    $"Remove {game.Name} from the library? Its files on disk are not touched.",
                    "Remove", "Cancel");
                if (choice == 0)
                {
                    Model.Library.RemoveGame(game, excludeFromImport: false);
                }
            }
        }

        private async void OnSettings(object sender, RoutedEventArgs e)
        {
            if (Model != null)
            {
                await new SettingsWindow { DataContext = Model.CreateSettings() }.ShowDialog(this);
                Model.SettingsClosed();
            }
        }

        /// <summary>Add Game › Manually…: a blank game in the editor, as upstream; cancelling removes it again.</summary>
        private async void OnAddGame(object sender, RoutedEventArgs e)
        {
            if (Model == null)
            {
                return;
            }

            var game = Model.Library.AddBlankGame();
            if (!await EditAndWait(game.Id))
            {
                Model.Library.DiscardBlankGame(game.Id);
            }
        }

        /// <summary>Add Game › Scan Automatically…: upstream's Select Games to Import.</summary>
        private async void OnScanAutomatically(object sender, RoutedEventArgs e) => await ShowAddGames(null);

        /// <summary>Add Game › Flatpak Application… (upstream: Microsoft Store application…): the same window, listing Flatpak apps.</summary>
        private async void OnAddFlatpak(object sender, RoutedEventArgs e) => await ShowAddGames(model => model.DetectInstalled(flatpakOnly: true));

        private async Task ShowAddGames(Func<AddGamesViewModel, Task> start)
        {
            if (Model == null)
            {
                return;
            }

            var model = new AddGamesViewModel(Model.Library);
            var window = new AddGamesWindow { DataContext = model };
            if (start != null)
            {
                window.Opened += async (_, _) => await start(model);
            }

            await window.ShowDialog<int>(this);
        }

        /// <summary>Add Game › Emulated Game…: upstream's emulated game import.</summary>
        private async void OnAddEmulated(object sender, RoutedEventArgs e)
        {
            if (Model == null)
            {
                return;
            }

            var window = new EmulatedGamesWindow { DataContext = new EmulatedGamesViewModel(Model.Library) };
            window.ConfigureEmulators = async () =>
            {
                // Set up emulators first, then come back to the import.
                if (await ShowEmulators(false) && Model.Library.Database.Emulators.Count > 0)
                {
                    OnAddEmulated(null, null);
                }
            };
            await window.ShowDialog<int>(this);
        }

        /// <summary>Library › Configure Emulators…</summary>
        private async void OnConfigureEmulators(object sender, RoutedEventArgs e) => await ShowEmulators(false);

        private async Task<bool> ShowEmulators(bool scanConfigs)
        {
            if (Model == null)
            {
                return false;
            }

            var window = new EmulatorsWindow { DataContext = new EmulatorsViewModel(Model.Library.Database) };
            if (scanConfigs)
            {
                window.ShowScanConfigs();
            }

            return await window.ShowDialog<bool>(this);
        }

        private void OnFocusSearch(object sender, RoutedEventArgs e) => SearchBox.Focus();
    }
}
