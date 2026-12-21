using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Playnite.UI.ViewModels;
using System;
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
