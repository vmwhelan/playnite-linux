using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Playnite;
using Playnite.Common;
using Playnite.UI.ViewModels;

namespace Playnite.UI.Views
{
    public partial class SettingsWindow : Window
    {
        private bool saved;

        public SettingsWindow()
        {
            InitializeComponent();
            // Closing with the window's X is a cancel, as in upstream.
            Closed += (_, _) =>
            {
                if (!saved)
                {
                    Model?.Cancel();
                }
            };
        }

        private SettingsViewModel Model => DataContext as SettingsViewModel;

        private void OnSave(object sender, RoutedEventArgs e)
        {
            saved = true;
            Model?.Save();
            Close();
        }

        private void OnCancel(object sender, RoutedEventArgs e) => Close();

        private void OnAllowAgain(object sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is ImportExclusionItem item)
            {
                Model.AllowAgain(item);
            }
        }

        private void OnSelectAllFields(object sender, RoutedEventArgs e) => Model?.SetAllMetadataFields(true);

        private void OnDeselectAllFields(object sender, RoutedEventArgs e) => Model?.SetAllMetadataFields(false);

        private void OnFillSortingNames(object sender, RoutedEventArgs e) => Model?.FillSortingNames();

        private async void OnCopyStreamStart(object sender, RoutedEventArgs e) => await CopyText(Model.StreamStartCommand, sender);

        private async void OnCopyStreamEnd(object sender, RoutedEventArgs e) => await CopyText(Model.StreamEndCommand, sender);

        private async System.Threading.Tasks.Task CopyText(string text, object sender)
        {
            if (Clipboard is { } clipboard)
            {
                await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, text);
                if (sender is Button button)
                {
                    button.Content = "Copied";
                }
            }
        }

        private void OnOpenDataFolder(object sender, RoutedEventArgs e) => ProcessStarter.StartUrl(Model.DataFolder);

        private void OnOpenLibraryFolder(object sender, RoutedEventArgs e) => ProcessStarter.StartUrl(Model.LibraryFolder);

        private async void OnBrowseBackupFolder(object sender, RoutedEventArgs e)
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions { Title = "Backup folder", AllowMultiple = false });
            var path = Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(folders.FirstOrDefault());
            if (path != null)
            {
                Model.BackupFolder = path;
            }
        }

        private void OnSourceUp(object sender, Avalonia.Interactivity.RoutedEventArgs e) => MoveSource(sender, -1);

        private void OnSourceDown(object sender, Avalonia.Interactivity.RoutedEventArgs e) => MoveSource(sender, 1);

        private void MoveSource(object sender, int direction)
        {
            if ((sender as Avalonia.Controls.Control)?.DataContext is MetadataSourceRow row && DataContext is SettingsViewModel model)
            {
                model.MoveSource(row, direction);
            }
        }

        private async void OnTestSteamGridDb(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (DataContext is SettingsViewModel model)
            {
                await model.TestSteamGridDb();
            }
        }

        private async void OnTestIgdb(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (DataContext is SettingsViewModel model)
            {
                await model.TestIgdb();
            }
        }

        private async void OnDownloadLaunchBox(object sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (DataContext is SettingsViewModel model)
            {
                await model.DownloadLaunchBox();
            }
        }
    }
}
