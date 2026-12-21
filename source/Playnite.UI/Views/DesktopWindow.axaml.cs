using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Playnite.UI.ViewModels;
using System;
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
            MenuItem Item(string header, Action action, string gesture = null)
            {
                var item = new MenuItem { Header = header };
                if (gesture != null)
                {
                    item.InputGesture = KeyGesture.Parse(gesture);
                }

                item.Click += (_, _) => action();
                return item;
            }

            if (library.CanPlaySelected)
            {
                items.Add(Item(game.PrimaryActionText, () => library.PlayCommand.Execute(null), "Enter"));
            }

            if (game.CanStopTracking)
            {
                items.Add(Item(game.StopText, () => library.CancelLaunchCommand.Execute(null)));
            }

            items.Add(new Separator());
            items.Add(Item(game.FavoriteMenuText, () => library.SetFavorite(game, !game.IsFavorite)));
            items.Add(Item(game.HiddenMenuText, () => library.SetHidden(game, !game.IsHidden)));
            items.Add(Item("Edit…", () => Edit(game), "F2"));
            if (library.Metadata != null)
            {
                var download = Item("Download metadata", () => _ = library.DownloadMetadataForGame(game));
                download.IsEnabled = !library.IsDownloadingMetadata;
                items.Add(download);
            }
            items.Add(new Separator());
            if (library.CanUninstallGame(game))
            {
                items.Add(Item("Uninstall…", () => Uninstall(game)));
            }

            items.Add(Item("Remove…", () => Remove(game), "Delete"));

            var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            foreach (var item in items)
            {
                flyout.Items.Add(item);
            }

            flyout.ShowAt(anchor);
        }

        private void OnStopMetadata(object sender, RoutedEventArgs e) => Model?.Library.CancelMetadataDownload();

        /// <summary>Rows span the window even when the columns are narrower (selection, hover).</summary>
        private void OnTableScrollerSize(object sender, SizeChangedEventArgs e) =>
            TablePanel.MinWidth = Math.Max(0, e.NewSize.Width - TablePanel.Margin.Left - 1);

        private void Edit(GameViewModel game)
        {
            if (game != null)
            {
                EditById(game.Id);
            }
        }

        private async void EditById(Guid gameId)
        {
            var editor = Model?.Library.CreateEditor(gameId);
            if (editor != null)
            {
                await new EditGameWindow { DataContext = editor }.ShowDialog<bool>(this);
            }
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

        private async void OnAddGame(object sender, RoutedEventArgs e)
        {
            var path = await EditGameWindow.PickFile(this, "Choose the game's program, script or .exe");
            if (path == null)
            {
                return;
            }

            var game = Model.Library.AddGameFromFile(path);
            // Let the user fix the guessed name and add art right away.
            EditById(game.Id);
        }

        private void OnFocusSearch(object sender, RoutedEventArgs e) => SearchBox.Focus();
    }
}
