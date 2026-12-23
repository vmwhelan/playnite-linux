using Avalonia;
using Avalonia.Layout;
using Avalonia.Media;
using Playnite.Common;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Playnite.UI.ViewModels;
using System;
using System.Collections.Generic;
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
                MiddleDragScroll.Attach(list);
            }

            KeyDown += (_, e) =>
            {
                if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control)
                {
                    // Upstream: Ctrl+F opens the search window (the filter box is still a click away).
                    OpenSearch();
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
            if (sender is not ListBox list || Model == null)
            {
                return;
            }

            // Ctrl/Shift-click selections; a Shift range can take in group headers, which aren't games.
            var games = list.SelectedItems?.OfType<GameViewModel>().ToList() ?? new System.Collections.Generic.List<GameViewModel>();
            if (list.IsEffectivelyVisible)
            {
                Model.Library.SelectedGames = games;
            }

            if (list.SelectedItem is not GameGroupHeader || games.Count > 1)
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
                    RemoveGames(Model?.Library.ActionGames());
                    e.Handled = true;
                    break;
                case Key.F2:
                case Key.F3: // upstream's Edit key
                    EditGames(Model?.Library.ActionGames());
                    e.Handled = true;
                    break;
            }
        }

        private void OnListContextRequested(object sender, ContextRequestedEventArgs e)
        {
            var item = (e.Source as Control)?.FindAncestorOfType<ListBoxItem>(true);
            if (item?.DataContext is GameGroupHeader header && Model != null)
            {
                ShowGroupMenu(header, item);
                e.Handled = true;
                return;
            }
            if (item?.DataContext is GameViewModel game)
            {
                // Right-click inside a multiple selection acts on all of it, as upstream.
                var games = Model.Library.ActionGames(game);
                if (games.Count > 1)
                {
                    ShowGamesMenu(games, item);
                }
                else
                {
                    Model.Library.SelectedGame = game;
                    ShowGameMenu(game, item);
                }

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

            AddAddonItems(items, new System.Collections.Generic.List<Playnite.SDK.Models.Game> { game.Game });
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

        /// <summary>A group header's menu: pin it to the top of this grouping (e.g. PC platforms first), or reorder the pinned ones.</summary>
        private void ShowGroupMenu(GameGroupHeader header, Control anchor)
        {
            var library = Model.Library;
            var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            MenuItem Item(string text, Action action, bool enabled = true)
            {
                var item = new MenuItem { Header = text, IsEnabled = enabled };
                item.Click += (_, _) => action();
                return item;
            }

            flyout.Items.Add(header.IsPinned
                ? Item("Unpin", () => library.SetPinned(header, false))
                : Item("Pin to Top", () => library.SetPinned(header, true)));
            if (header.IsPinned)
            {
                flyout.Items.Add(Item("Move Up", () => library.MovePinned(header, -1), library.CanMovePinned(header, -1)));
                flyout.Items.Add(Item("Move Down", () => library.MovePinned(header, 1), library.CanMovePinned(header, 1)));
            }

            flyout.Items.Add(new Separator());
            flyout.Items.Add(Item(header.IsCollapsed ? "Expand" : "Collapse", () => library.ToggleGroup(header)));
            flyout.ShowAt(anchor);
        }

        /// <summary>Upstream's game menu for several selected games.</summary>
        public void ShowGamesMenu(System.Collections.Generic.IReadOnlyList<GameViewModel> games, Control anchor)
        {
            var library = Model?.Library;
            if (library == null || games.Count == 0)
            {
                return;
            }

            var items = new System.Collections.Generic.List<Control>();
            MenuItem Item(string header, Action action, string glyph = null, string gesture = null, IBrush iconBrush = null)
            {
                var item = new MenuItem
                {
                    Header = header,
                    Icon = glyph == null ? null : new TextBlock
                    {
                        Text = glyph,
                        FontFamily = (FontFamily)this.FindResource("IcoFont"),
                        FontSize = 15,
                        Foreground = iconBrush,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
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

            var title = new MenuItem { Header = $"{games.Count} games selected", IsEnabled = false };
            items.Add(title);
            items.Add(new Separator());
            items.Add(Item("Create Desktop Shortcuts", () => library.CreateDesktopShortcuts(games), "\uef20"));
            if (games.Any(g => !g.IsFavorite))
            {
                items.Add(Item("Add to Favorites", () => library.SetFavorite(games, true), "\uef25", iconBrush: Brushes.Yellow));
            }

            if (games.Any(g => g.IsFavorite))
            {
                items.Add(Item("Remove from Favorites", () => library.SetFavorite(games, false), "\uef25"));
            }

            if (games.Any(g => !g.IsHidden))
            {
                items.Add(Item("Hide", () => library.SetHidden(games, true), "\uef22"));
            }

            if (games.Any(g => g.IsHidden))
            {
                items.Add(Item("Unhide", () => library.SetHidden(games, false), "\uef21"));
            }

            var size = Item("Install Size", null, "\uef43");
            size.Items.Add(Item("Calculate for All", () => _ = library.CalculateInstallSizes(games, onlyMissing: false)));
            size.Items.Add(Item("Calculate Missing Only", () => _ = library.CalculateInstallSizes(games, onlyMissing: true)));
            items.Add(size);
            items.Add(Item("Edit…", () => EditGames(games), "\ueded", "F3"));
            items.Add(Item("Set Category…", () => SetCategories(games)));
            var statuses = Item("Set Completion Status", null);
            statuses.Items.Add(Item("None", () => library.SetCompletionStatus(games, Guid.Empty)));
            foreach (var status in library.Database.CompletionStatuses.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var id = status.Id;
                var item = Item(status.Name, () => library.SetCompletionStatus(games, id));
                item.ToggleType = MenuItemToggleType.Radio;
                item.IsChecked = games.All(g => g.Game.CompletionStatusId == id);
                statuses.Items.Add(item);
            }

            items.Add(statuses);
            if (library.Metadata != null)
            {
                var download = Item("Download Metadata", () => _ = library.DownloadMetadataFor(games.ToList()), "\uefd1");
                download.IsEnabled = !library.IsDownloadingMetadata;
                items.Add(download);
            }

            AddAddonItems(items, games.Select(g => g.Game).ToList());
            items.Add(new Separator());
            items.Add(Item("Remove", () => RemoveGames(games), "\uec53", "Delete", Brushes.OrangeRed));

            var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            foreach (var item in items)
            {
                flyout.Items.Add(item);
            }

            flyout.ShowAt(anchor);
        }

        private async void SetCategories(System.Collections.Generic.IReadOnlyList<GameViewModel> games)
        {
            var library = Model?.Library;
            if (library == null || games.Count == 0)
            {
                return;
            }

            var change = await CategoryDialog.ShowMany(this, library.Database,
                games.Select(g => (System.Collections.Generic.IList<Guid>)(g.Game.CategoryIds ?? new System.Collections.Generic.List<Guid>())).ToList());
            if (change != null)
            {
                library.ChangeCategories(games, change.Value.Add, change.Value.Remove);
            }
        }

        private void EditGames(System.Collections.Generic.IReadOnlyList<GameViewModel> games)
        {
            if (games == null || games.Count == 0)
            {
                return;
            }

            if (games.Count == 1)
            {
                Edit(games[0]);
                return;
            }

            _ = new BulkEditWindow { DataContext = new BulkEditViewModel(games.Select(g => g.Game).ToList(), Model.Library.Database) }.ShowDialog<bool>(this);
        }

        private async void RemoveGames(System.Collections.Generic.IReadOnlyList<GameViewModel> games)
        {
            if (games == null || games.Count == 0)
            {
                return;
            }

            if (games.Count == 1)
            {
                Remove(games[0]);
                return;
            }

            var libraryGames = games.Count(g => g.IsLibraryGame);
            var choice = libraryGames > 0
                ? await MessageDialog.Show(this, "Remove games?",
                    $"Remove {games.Count} games from the library? {libraryGames} of them come from a library (Steam, Heroic...) and stay installed there; " +
                    "unless you keep them out of future updates, the next library update adds them back. Files on disk are not touched.",
                    "Remove and keep out", "Remove", "Cancel")
                : await MessageDialog.Show(this, "Remove games?",
                    $"Remove {games.Count} games from the library? Their files on disk are not touched.", "Remove", "Cancel");
            if (choice == 0 || (libraryGames > 0 && choice == 1))
            {
                Model.Library.RemoveGames(games, excludeFromImport: libraryGames > 0 && choice == 0);
            }
        }

        /// <summary>Upstream's "Save filter preset": a name, and whether to keep sort and grouping.</summary>
        private async void OnSavePreset(object sender, RoutedEventArgs e)
        {
            var presets = Model?.Presets;
            if (presets == null)
            {
                return;
            }

            var withView = new TextPrompt.Toggle("Save sorting and grouping too", true);
            var fullscreen = new TextPrompt.Toggle("Show in fullscreen mode's quick selection", false);
            var name = await TextPrompt.Show(this, "Save Filter Preset", "Preset name", presets.Active?.Name, withView, fullscreen);
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            var existing = presets.FindByName(name);
            if (existing != null && await MessageDialog.Show(this, "Replace preset?",
                    $"A preset named \"{existing.Name}\" already exists. Replace it with the current filters?", "Replace", "Cancel") != 0)
            {
                return;
            }

            presets.Save(name, withView.Value, fullscreen.Value);
        }

        private async void OnRenamePreset(object sender, RoutedEventArgs e)
        {
            var presets = Model?.Presets;
            var preset = presets?.Active;
            if (preset == null)
            {
                return;
            }

            var fullscreen = new TextPrompt.Toggle("Show in fullscreen mode's quick selection", preset.ShowInFullscreeQuickSelection);
            var name = await TextPrompt.Show(this, "Rename Filter Preset", "Preset name", preset.Name, fullscreen);
            if (!string.IsNullOrWhiteSpace(name))
            {
                presets.Rename(preset, name, fullscreen.Value);
            }
        }

        private async void OnRemovePreset(object sender, RoutedEventArgs e)
        {
            var presets = Model?.Presets;
            var preset = presets?.Active;
            if (preset != null && await MessageDialog.Show(this, "Delete preset?", $"Delete the filter preset \"{preset.Name}\"? Your games aren't affected.", "Delete", "Cancel") == 0)
            {
                presets.Remove(preset);
            }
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

        private LibraryViewModel hookedLibrary;

        private readonly System.Collections.Generic.Dictionary<ScrollViewer, Vector> scrollBeforeUpdate = new();

        /// <summary>
        /// Rows taken out or put in (a group folding) keep the list where it was. Avalonia's list keeps a row
        /// that had focus and scrolls back to it when rows before it change, so with a game clicked further
        /// down, folding a group above it jumped down to that game.
        /// </summary>
        private void OnDisplayItemsUpdating(bool updating, bool keepScroll)
        {
            if (updating)
            {
                scrollBeforeUpdate.Clear();
                foreach (var list in new[] { GameGrid, DetailsList, GameTable })
                {
                    if (list.IsEffectivelyVisible && list.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is ScrollViewer scroller)
                    {
                        scrollBeforeUpdate[scroller] = scroller.Offset;
                    }
                }

                return;
            }

            if (!keepScroll)
            {
                scrollBeforeUpdate.Clear();
                return;
            }

            foreach (var (scroller, offset) in scrollBeforeUpdate.ToList())
            {
                void Restore(object sender, ScrollChangedEventArgs e)
                {
                    if (scroller.Offset != offset)
                    {
                        scroller.Offset = offset;
                    }
                }

                // The jump comes in the next layout pass; undo it there, before anything is drawn.
                scroller.ScrollChanged += Restore;
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    scroller.ScrollChanged -= Restore;
                    Restore(null, null);
                }, Avalonia.Threading.DispatcherPriority.Background);
            }

            scrollBeforeUpdate.Clear();
        }

        protected override void OnDataContextChanged(EventArgs e)
        {
            base.OnDataContextChanged(e);
            if (hookedLibrary != null)
            {
                hookedLibrary.DisplayItemsUpdating -= OnDisplayItemsUpdating;
            }

            hookedLibrary = Model?.Library;
            if (hookedLibrary != null)
            {
                hookedLibrary.DisplayItemsUpdating += OnDisplayItemsUpdating;
            }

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
            return editor != null && await new EditGameWindow { DataContext = editor, Metadata = Model.Library.Metadata, AppSettings = Model.AppSettings }.ShowDialog<bool>(this);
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

        private void OnFirstTimeSetup(object sender, RoutedEventArgs e) => _ = (Avalonia.Application.Current as App)?.RunFirstTimeSetup();

        /// <summary>Library › Download Metadata…</summary>
        private async void OnDownloadMetadata(object sender, RoutedEventArgs e)
        {
            if (Model?.Library.Metadata == null)
            {
                return;
            }

            var model = Model.CreateMetadataDownload();
            var options = await new DownloadMetadataWindow { DataContext = model }.ShowDialog<Playnite.Metadata.MetadataDownloadOptions>(this);
            if (options != null)
            {
                await Model.StartMetadataDownload(model, options);
            }
        }

        private bool CanHandOffData(App app, string what)
        {
            if (app?.Settings == null)
            {
                return false;
            }

            if (app.RunningGames > 0)
            {
                _ = MessageDialog.Show(this, what, "Close running games first: Playnite restarts to do this.", "OK");
                return false;
            }

            return true;
        }

        /// <summary>Main menu › Backup › Back Up Data…</summary>
        private async void OnBackupData(object sender, RoutedEventArgs e)
        {
            var app = Avalonia.Application.Current as App;
            if (!CanHandOffData(app, "Back Up Data"))
            {
                return;
            }

            var folder = Playnite.Linux.DataBackup.DefaultFolder;
            System.IO.Directory.CreateDirectory(folder);
            var file = await StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
            {
                Title = "Back Up Data",
                SuggestedFileName = Playnite.Linux.DataBackup.DefaultFileName(),
                DefaultExtension = "zip",
                SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(new Uri(folder)),
                FileTypeChoices = new[] { new Avalonia.Platform.Storage.FilePickerFileType("Zip archive") { Patterns = new[] { "*.zip" } } }
            });
            var path = file?.TryGetLocalPath();
            if (path == null)
            {
                return;
            }

            var media = new TextPrompt.Toggle("Include game media (covers, backgrounds and icons)", true);
            if (await MessageDialog.Show(this, "Back Up Data",
                    $"Your library and settings will be saved to {path}. Playnite closes its library and opens again to do this.",
                    new[] { media }, "Back Up", "Cancel") != 0)
            {
                return;
            }

            app.HandOffDataAction(new Playnite.Linux.PendingDataAction
            {
                Backup = Playnite.Linux.DataBackup.ManualOptions(PlaynitePaths.ConfigRootPath,
                    Playnite.Database.GameDatabase.GetFullDbPath(app.Settings.DatabasePath), path, media.Value)
            });
        }

        /// <summary>Main menu › Backup › Restore Data Backup…</summary>
        private async void OnRestoreData(object sender, RoutedEventArgs e)
        {
            var app = Avalonia.Application.Current as App;
            if (!CanHandOffData(app, "Restore Data Backup"))
            {
                return;
            }

            var folder = Playnite.Linux.DataBackup.DefaultFolder;
            var files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = "Restore Data Backup",
                AllowMultiple = false,
                SuggestedStartLocation = System.IO.Directory.Exists(folder) ? await StorageProvider.TryGetFolderFromPathAsync(new Uri(folder)) : null,
                FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("Playnite backup") { Patterns = new[] { "*.zip" } } }
            });
            var path = files?.FirstOrDefault()?.TryGetLocalPath();
            if (path == null)
            {
                return;
            }

            List<Playnite.BackupDataItem> contents;
            try
            {
                contents = Playnite.Linux.DataBackup.Contents(path);
            }
            catch (Exception ex)
            {
                await MessageDialog.Show(this, "Restore Data Backup", $"Couldn't read {System.IO.Path.GetFileName(path)}: {ex.Message}", "OK");
                return;
            }

            var labels = new Dictionary<Playnite.BackupDataItem, string>
            {
                [Playnite.BackupDataItem.Settings] = "Settings",
                [Playnite.BackupDataItem.Library] = "Library (games and their details)",
                [Playnite.BackupDataItem.LibraryFiles] = "Game media (covers, backgrounds and icons)",
            };
            var toggles = contents.Where(labels.ContainsKey).Select(a => (Item: a, Toggle: new TextPrompt.Toggle(labels[a], true))).ToList();
            if (toggles.Count == 0)
            {
                await MessageDialog.Show(this, "Restore Data Backup", $"{System.IO.Path.GetFileName(path)} isn't a Playnite backup.", "OK");
                return;
            }

            if (await MessageDialog.Show(this, "Restore Data Backup",
                    $"Restore from {System.IO.Path.GetFileName(path)}? The checked parts replace what you have now. What's there now is saved first (in Playnite's data folder, under Backup), so you can undo it. Playnite closes and opens again to do this.",
                    toggles.Select(a => a.Toggle).ToArray(), "Restore", "Cancel") != 0)
            {
                return;
            }

            var items = toggles.Where(a => a.Toggle.Value).Select(a => a.Item).ToList();
            if (items.Count == 0)
            {
                return;
            }

            if (items.Contains(Playnite.BackupDataItem.Settings) && contents.Contains(Playnite.BackupDataItem.ExtensionsData))
            {
                items.Add(Playnite.BackupDataItem.ExtensionsData);
            }

            app.HandOffDataAction(new Playnite.Linux.PendingDataAction
            {
                Restore = new Playnite.BackupRestoreOptions
                {
                    BackupFile = path,
                    DataDir = PlaynitePaths.ConfigRootPath,
                    LibraryDir = Playnite.Database.GameDatabase.GetFullDbPath(app.Settings.DatabasePath),
                    RestoreItems = items
                }
            });
        }

        /// <summary>Library › Library Manager…</summary>
        private async void OnLibraryManager(object sender, RoutedEventArgs e)
        {
            if (Model == null)
            {
                return;
            }

            await new LibraryManagerWindow { DataContext = new LibraryManagerViewModel(Model.Library.Database) }.ShowDialog(this);
            Model.Library.Refresh();
        }

        /// <summary>Library › Software Tools…</summary>
        private async void OnSoftwareTools(object sender, RoutedEventArgs e)
        {
            if (Model != null)
            {
                await new SoftwareToolsWindow { DataContext = new SoftwareToolsViewModel(Model.Library.Database) }.ShowDialog<bool>(this);
            }
        }

        /// <summary>Upstream's Tools menu: the software tools, then their editor.</summary>
        private void OnToolsMenuOpened(object sender, RoutedEventArgs e)
        {
            if (Model == null || e.Source != ToolsMenu)
            {
                return;
            }

            ToolsMenu.Items.Clear();
            foreach (var tool in Model.Library.Database.SoftwareApps.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var item = new MenuItem { Header = tool.Name.Replace("_", "__") };
                var id = tool.Id;
                item.Click += (_, _) => Model.Library.StartSoftwareTool(id);
                ToolsMenu.Items.Add(item);
            }

            if (ToolsMenu.Items.Count > 0)
            {
                ToolsMenu.Items.Add(new Separator());
            }

            var configure = new MenuItem { Header = "Software Tools…" };
            configure.Click += OnSoftwareTools;
            ToolsMenu.Items.Add(configure);
        }

        /// <summary>Add-ons' entries for the games' menu, after a separator.</summary>
        private void AddAddonItems(System.Collections.Generic.List<Control> items, System.Collections.Generic.List<Playnite.SDK.Models.Game> games)
        {
            var addons = Model?.Addons;
            if (addons == null)
            {
                return;
            }

            var entries = addons.GameMenuItems(games);
            if (entries.Count > 0)
            {
                items.Add(new Separator());
                items.AddRange(AddonMenuBuilder.Build(entries, entry => addons.RunGameMenuItem(entry, games)));
            }
        }

        /// <summary>Upstream's main menu Extensions: the add-ons' entries, asked for each time it opens.</summary>
        private void OnExtensionsMenuOpened(object sender, RoutedEventArgs e)
        {
            if (Model?.Addons is not { } addons || e.Source != ExtensionsMenu)
            {
                return;
            }

            ExtensionsMenu.Items.Clear();
            foreach (var item in AddonMenuBuilder.Build(addons.MainMenuItems(), addons.RunMainMenuItem))
            {
                ExtensionsMenu.Items.Add(item);
            }

            if (ExtensionsMenu.Items.Count > 0)
            {
                ExtensionsMenu.Items.Add(new Separator());
            }

            var settings = new MenuItem { Header = "Add-on Settings…" };
            settings.Click += (_, _) => OpenSettingsPage("Add-ons");
            ExtensionsMenu.Items.Add(settings);
            var browse = new MenuItem { Header = "Browse Add-ons…" };
            browse.Click += async (_, _) => await AddonBrowserWindow.Open(this, addons.Installed.Select(a => a.Id));
            ExtensionsMenu.Items.Add(browse);
        }

        /// <summary>Opens Settings on a page (by title, sub-pages too).</summary>
        public async void OpenSettingsPage(string title)
        {
            if (Model == null)
            {
                return;
            }

            var settings = Model.CreateSettings();
            settings.SelectedPage = settings.AllPages.FirstOrDefault(a => a.Title == title) ?? settings.SelectedPage;
            await new SettingsWindow { DataContext = settings }.ShowDialog(this);
            Model.SettingsClosed();
        }

        /// <summary>The search window, with its box filled in.</summary>
        public void OpenSearch(string text)
        {
            if (Model == null)
            {
                return;
            }

            var search = CreateSearch();
            search.SearchTerm = text ?? string.Empty;
            new SearchWindow { DataContext = search }.ShowDialog(this);
        }

        /// <summary>The editor for one game, or the bulk editor for several; true when saved.</summary>
        public async Task<bool> EditGames(System.Collections.Generic.List<Guid> ids)
        {
            if (Model == null || ids == null || ids.Count == 0)
            {
                return false;
            }

            if (ids.Count == 1)
            {
                return await EditAndWait(ids[0]);
            }

            var games = ids.Select(id => Model.Library.Database.Games[id]).Where(a => a != null).ToList();
            return await new BulkEditWindow { DataContext = new BulkEditViewModel(games, Model.Library.Database) }.ShowDialog<bool>(this);
        }

        /// <summary>Upstream's Open Client: the launchers found on this computer.</summary>
        private void OnClientsMenuOpened(object sender, RoutedEventArgs e)
        {
            if (Model == null || e.Source != ClientsMenu)
            {
                return;
            }

            ClientsMenu.Items.Clear();
            foreach (var library in Model.Library.Libraries.Where(a => a.CanOpenClient))
            {
                var item = new MenuItem { Header = library.Launcher };
                var target = library;
                item.Click += (_, _) => Model.Library.OpenClient(target);
                ClientsMenu.Items.Add(item);
            }

            if (ClientsMenu.Items.Count == 0)
            {
                ClientsMenu.Items.Add(new MenuItem { Header = "(none found)", IsEnabled = false });
            }
        }

        private void OnHelpGuide(object sender, RoutedEventArgs e) => ProcessStarter.StartUrl(Playnite.Linux.AppInfo.GuideUrl);

        private void OnHelpManual(object sender, RoutedEventArgs e) => ProcessStarter.StartUrl(UrlConstants.SdkDocs);

        private void OnHelpProject(object sender, RoutedEventArgs e) => ProcessStarter.StartUrl(Playnite.Linux.AppInfo.RepositoryUrl);

        private async void OnAbout(object sender, RoutedEventArgs e) => await new AboutWindow().ShowDialog(this);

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

        private void OnFocusSearch(object sender, RoutedEventArgs e) => OpenSearch();

        /// <summary>The menu's commands, for the search window.</summary>
        private List<SearchCommand> SearchCommands()
        {
            var none = new RoutedEventArgs();
            void Run(System.Windows.Input.ICommand command)
            {
                if (command?.CanExecute(null) == true)
                {
                    command.Execute(null);
                }
            }

            var library = Model.Library;
            var commands = new List<SearchCommand>
            {
                new("Add Game", "Manually…", () => OnAddGame(this, none)),
                new("Add Game", "Scan Automatically…", () => OnScanAutomatically(this, none)),
                new("Add Game", "Emulated Game…", () => OnAddEmulated(this, none)),
                new("Add Game", "Flatpak Application…", () => OnAddFlatpak(this, none)),
                new("Library", "Download Metadata…", () => OnDownloadMetadata(this, none)),
                new("Library", "Library Manager…", () => OnLibraryManager(this, none)),
                new("Library", "Configure Emulators…", () => OnConfigureEmulators(this, none)),
                new("Library", "Sync with ES-DE", () => Run(library.SyncEsDeCommand)),
                new("Backup", "Back Up Data…", () => OnBackupData(this, none)),
                new("Backup", "Restore Data Backup…", () => OnRestoreData(this, none)),
                new("Update Game Library", "Update All", () => Run(library.UpdateLibraryCommand)),
                new("Update Game Library", "Emulated Folders", () => Run(library.UpdateEmulatedCommand)),
                new(null, "Pick a Random Game", () => Run(Model.PickRandomGameCommand)),
                new(null, "Settings…", () => OnSettings(this, none)),
                new(null, "First-Time Setup…", () => OnFirstTimeSetup(this, none)),
                new("View", "Details", () => Run(Model.ShowDetailsCommand)),
                new("View", "Grid", () => Run(Model.ShowGridCommand)),
                new("View", "List", () => Run(Model.ShowListCommand)),
                new(null, "Switch to Fullscreen Mode", () => Run(Model.OpenFullscreenCommand)),
                new(null, "Exit", () => Run(Model.ExitCommand)),
            };
            if (Model.CanStartGamescopeSession)
            {
                commands.Add(new SearchCommand(null, "Start Gamescope Session", () => Run(Model.StartGamescopeSessionCommand)));
            }

            if (Model.Addons is { } addons)
            {
                foreach (var item in addons.SearchCommands().Where(a => a.PrimaryAction?.Action != null))
                {
                    var action = item.PrimaryAction.Action;
                    commands.Add(new SearchCommand(item.Description ?? "Add-ons", item.Name, () => addons.RunAction(item.Name, action)));
                }
            }

            return commands;
        }

        /// <summary>Upstream's search window (Ctrl+F).</summary>
        public SearchViewModel CreateSearch()
        {
            var library = Model.Library;
            return new SearchViewModel(library, SearchCommands(),
                goTo: GoToGame,
                play: game =>
                {
                    GoToGame(game);
                    if (library.PlayCommand.CanExecute(null))
                    {
                        library.PlayCommand.Execute(null);
                    }
                },
                edit: game => EditById(game.Id))
            {
                KeywordSearch = AddonKeywordSearch
            };
        }

        /// <summary>An add-on's keyword search (Plugin.Searches): "keyword what" searches in the add-on.</summary>
        private (string Heading, Func<System.Threading.CancellationToken, List<SearchResult>> Run)? AddonKeywordSearch(string term)
        {
            if (Model?.Addons is not { } addons || term.IsNullOrWhiteSpace())
            {
                return null;
            }

            foreach (var search in addons.AllPlugins.SelectMany(p => p.Searches ?? new List<Playnite.SDK.Plugins.SearchSupport>()))
            {
                var keyword = search.DefaultKeyword;
                if (keyword.IsNullOrWhiteSpace() || search.Context == null || !term.StartsWith(keyword + " ", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var rest = term.Substring(keyword.Length + 1).Trim();
                var context = search.Context;
                return (search.Name ?? keyword, token =>
                {
                    var args = new Playnite.SDK.Plugins.GetSearchResultsArgs { SearchTerm = rest, CancelToken = token, GameFilterSettings = new Playnite.SDK.Plugins.GameSearchFilterSettings() };
                    return (context.GetSearchResults(args) ?? Enumerable.Empty<Playnite.SDK.Plugins.SearchItem>())
                        .Where(a => a?.PrimaryAction?.Action != null)
                        .Take(200)
                        .Select(a => new SearchResult
                        {
                            Title = a.Name,
                            Subtitle = a.Description,
                            Command = new SearchCommand(null, a.Name, () => addons.RunAction(a.Name, a.PrimaryAction.Action)),
                            PrimaryText = a.PrimaryAction.Name ?? "Run"
                        }).ToList();
                });
            }

            return null;
        }

        /// <summary>Selects a game in the library, clearing filters that hide it.</summary>
        public void GoToGame(GameViewModel game)
        {
            var library = Model?.Library;
            if (library == null || game == null)
            {
                return;
            }

            if (!library.Games.Contains(game))
            {
                library.SearchText = string.Empty;
                library.Filters.Clear();
                if (game.Game.Hidden)
                {
                    library.Filters.Hidden = true;
                }
            }

            library.SelectedGame = library.Games.FirstOrDefault(a => a.Id == game.Id) ?? game;
        }

        private void OpenSearch()
        {
            if (Model == null)
            {
                return;
            }

            new SearchWindow { DataContext = CreateSearch() }.ShowDialog(this);
        }
    }
}
