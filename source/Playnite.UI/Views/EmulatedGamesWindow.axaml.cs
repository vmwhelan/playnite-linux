using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Playnite.UI.ViewModels;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace Playnite.UI.Views
{
    /// <summary>Add Game › Emulated Game…. Returns the number of games added.</summary>
    public partial class EmulatedGamesWindow : Window
    {
        public EmulatedGamesWindow()
        {
            InitializeComponent();
            GameList.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Space && GameList.SelectedItem is ScannedGameRow row && e.Source is not TextBox)
                {
                    row.Import = !row.Import;
                    e.Handled = true;
                }
            };
            Closed += (_, _) => Model?.Cancel();
            GameList.ContextRequested += OnGameContext;
        }

        /// <summary>Upstream's result menu: exclude the selected games' files, or the folders they're in, from later scans.</summary>
        private void OnGameContext(object sender, ContextRequestedEventArgs e)
        {
            var clicked = (e.Source as Control)?.DataContext as ScannedGameRow;
            var rows = GameList.SelectedItems?.OfType<ScannedGameRow>().ToList() ?? new System.Collections.Generic.List<ScannedGameRow>();
            if (clicked != null && !rows.Contains(clicked))
            {
                rows = new System.Collections.Generic.List<ScannedGameRow> { clicked };
                GameList.SelectedItem = clicked;
            }

            if (rows.Count == 0)
            {
                return;
            }

            var many = rows.Count > 1 || rows.Sum(a => a.Game.Roms?.Count ?? 0) > 1;
            var files = new MenuItem { Header = many ? "Exclude these files from scans" : "Exclude this file from scans" };
            files.Click += (_, _) => Model.Exclude(rows, folders: false);
            var folders = new MenuItem { Header = many ? "Exclude their folders from scans" : "Exclude its folder from scans" };
            folders.Click += (_, _) => Model.Exclude(rows, folders: true);
            var menu = new ContextMenu { Items = { files, folders } };
            menu.Open(GameList);
            e.Handled = true;
        }

        private EmulatedGamesViewModel Model => DataContext as EmulatedGamesViewModel;

        /// <summary>Opens Configure Emulators (no emulators yet); the owner reopens this window afterwards.</summary>
        public Func<Task> ConfigureEmulators { get; set; }

        private void OnAddScanner(object sender, RoutedEventArgs e) => Model.AddScanner();

        private void OnAddSaved(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu();
            foreach (var saved in Model.SavedConfigs)
            {
                var item = new MenuItem { Header = saved.Name.IsNullOrWhiteSpace() ? saved.Directory : saved.Name };
                item.Click += (_, _) => Model.AddSaved(saved);
                menu.Items.Add(item);
            }

            menu.Open(SavedButton);
        }

        private void OnAddEsDe(object sender, RoutedEventArgs e) => Model.AddEsDeSystems();

        private void OnRemoveScanner(object sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is ScanConfigItem item)
            {
                Model.RemoveScanner(item);
            }
        }

        private async void OnStartScan(object sender, RoutedEventArgs e) => await Model.StartScan();

        private void OnCancelScan(object sender, RoutedEventArgs e) => Model.Cancel();

        private void OnBack(object sender, RoutedEventArgs e) => Model.BackToSetup();

        private void OnSelectAll(object sender, RoutedEventArgs e) => Model.SelectAll(true);

        private void OnDeselectAll(object sender, RoutedEventArgs e) => Model.SelectAll(false);

        private void OnImport(object sender, RoutedEventArgs e) => Close(Model.Import().Count);

        private void OnClose(object sender, RoutedEventArgs e) => Close(0);

        private async void OnConfigureEmulators(object sender, RoutedEventArgs e)
        {
            if (ConfigureEmulators != null)
            {
                Close(-1);
                await ConfigureEmulators();
            }
        }
    }
}
