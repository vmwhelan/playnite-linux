using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Playnite.UI.ViewModels;

namespace Playnite.UI.Views
{
    /// <summary>Upstream's Emulation Import Wizard. Returns the emulators to add (null when closed).</summary>
    public partial class EmulatorImportWindow : Window
    {
        public EmulatorImportWindow()
        {
            InitializeComponent();
            EmulatorList.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Space && EmulatorList.SelectedItem is DetectedEmulatorRow row)
                {
                    row.Import = !row.Import;
                    e.Handled = true;
                }
            };
        }

        private EmulatorImportViewModel Model => DataContext as EmulatorImportViewModel;

        private async void OnScanFolder(object sender, RoutedEventArgs e)
        {
            var folder = await EditGameWindow.PickFolder(this, "Folder with emulators");
            if (folder != null)
            {
                await Model.ScanFolder(folder);
            }
        }

        private void OnSelectAll(object sender, RoutedEventArgs e) => Model.SelectAll(true);

        private void OnDeselectAll(object sender, RoutedEventArgs e) => Model.SelectAll(false);

        private void OnImport(object sender, RoutedEventArgs e) => Close(Model.Checked());

        private void OnClose(object sender, RoutedEventArgs e) => Close(null);
    }
}
