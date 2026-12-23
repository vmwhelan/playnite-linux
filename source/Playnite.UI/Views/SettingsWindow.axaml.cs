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

        private async void OnSave(object sender, RoutedEventArgs e)
        {
            var problems = Model?.VerifyAddons() ?? new System.Collections.Generic.List<string>();
            if (problems.Count > 0)
            {
                await MessageDialog.Show(this, "Add-on settings", "Some add-on settings need changing before they can be saved:\n\n" + string.Join("\n", problems), "OK");
                return;
            }

            saved = true;
            Model?.Save();
            Close();
        }

        private void OnCancel(object sender, RoutedEventArgs e) => Close();

        private void OnOpenAddonsFolder(object sender, RoutedEventArgs e)
        {
            System.IO.Directory.CreateDirectory(Model.AddonsFolder);
            OpenFolder(Model.AddonsFolder);
        }

        private void OnOpenAddonFolder(object sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is AddonRow row)
            {
                OpenFolder(row.Folder);
            }
        }

        private static void OpenFolder(string path) => ProcessStarter.StartUrl(path);

        private async void OnInstallAddon(object sender, RoutedEventArgs e)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = "Install Add-on",
                FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("Playnite add-on") { Patterns = new[] { "*.pext" } } }
            });
            var path = Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(files.FirstOrDefault());
            if (path != null)
            {
                Model.InstallAddonPackage(path);
            }
        }

        private void OnStartGamescopeSession(object sender, RoutedEventArgs e) => Services.GamescopeSession.StartFromDesktop();

        private async void OnAddGamescopeLogin(object sender, RoutedEventArgs e) => await Model.SetGamescopeOnLoginScreen(true);

        private async void OnRemoveGamescopeLogin(object sender, RoutedEventArgs e) => await Model.SetGamescopeOnLoginScreen(false);

        private async void OnBrowseAddons(object sender, RoutedEventArgs e)
        {
            if (await AddonBrowserWindow.Open(this, Model.InstalledAddonIds()))
            {
                Model.AddonsStatus = "Restart Playnite to load the add-ons you installed.";
            }
        }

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
