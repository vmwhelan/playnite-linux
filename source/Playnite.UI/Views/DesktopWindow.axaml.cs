using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Playnite.UI.Services;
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
            GameGrid.DoubleTapped += (_, _) => Model?.Library.PlayCommand.Execute(null);
            GameGrid.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    Model?.Library.PlayCommand.Execute(null);
                    e.Handled = true;
                }
                else if (e.Key == Key.Delete)
                {
                    OnRemoveSelected(null, null);
                    e.Handled = true;
                }
                else if (e.Key == Key.F2)
                {
                    OnEditSelected(null, null);
                    e.Handled = true;
                }
            };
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
            };
        }

        private DesktopViewModel Model => DataContext as DesktopViewModel;

        // Covers load when their tile is first realized, not all at startup.
        private void OnTileLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is Control { DataContext: GameViewModel game })
            {
                game.EnsureCover();
            }
        }

        private static GameViewModel ItemOf(object sender) => (sender as Control)?.DataContext as GameViewModel;

        private void OnPlayItem(object sender, RoutedEventArgs e)
        {
            if (ItemOf(sender) is GameViewModel game)
            {
                Model.Library.SelectedGame = game;
                Model.Library.PlayCommand.Execute(null);
            }
        }

        private void OnEditItem(object sender, RoutedEventArgs e) => Edit(ItemOf(sender));

        private void OnRemoveItem(object sender, RoutedEventArgs e) => Remove(ItemOf(sender));

        private void OnEditSelected(object sender, RoutedEventArgs e) => Edit(Model?.Library.SelectedGame);

        private void OnRemoveSelected(object sender, RoutedEventArgs e) => Remove(Model?.Library.SelectedGame);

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
    }
}
