using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Playnite.UI.ViewModels;
using System.Linq;

namespace Playnite.UI.Views
{
    /// <summary>Upstream's "Select Games to Import" window. Returns the number of games added.</summary>
    public partial class AddGamesWindow : Window
    {
        public AddGamesWindow()
        {
            InitializeComponent();
            // Space toggles the selected row, as in upstream's list.
            ProgramList.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Space && ProgramList.SelectedItem is ProgramRow row)
                {
                    row.Import = !row.Import;
                    e.Handled = true;
                }
            };
            Closed += (_, _) => Model?.Cancel();
        }

        private AddGamesViewModel Model => DataContext as AddGamesViewModel;

        private async void OnBrowse(object sender, RoutedEventArgs e)
        {
            var path = await EditGameWindow.PickFile(this, "Choose a program, script, AppImage or .exe");
            if (path != null)
            {
                Model.AddFile(path);
            }
        }

        private async void OnScanFolder(object sender, RoutedEventArgs e)
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Folder to scan for games" });
            var path = folders.FirstOrDefault()?.TryGetLocalPath();
            if (path != null)
            {
                await Model.ScanFolder(path);
            }
        }

        private async void OnDetectInstalled(object sender, RoutedEventArgs e) => await Model.DetectInstalled();

        private void OnAddGames(object sender, RoutedEventArgs e) => Close(Model.AddChecked().Count);

        private void OnCancel(object sender, RoutedEventArgs e) => Close(0);
    }
}
