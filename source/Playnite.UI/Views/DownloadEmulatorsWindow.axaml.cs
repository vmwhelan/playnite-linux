using Avalonia.Controls;
using Avalonia.Interactivity;
using Playnite.UI.ViewModels;

namespace Playnite.UI.Views
{
    /// <summary>Closes with true when the user wants the Emulation Import Wizard next.</summary>
    public partial class DownloadEmulatorsWindow : Window
    {
        public DownloadEmulatorsWindow()
        {
            InitializeComponent();
            Opened += (_, _) => this.FindControl<TextBox>("FilterBox")?.Focus();
        }

        private DownloadEmulatorsViewModel Model => DataContext as DownloadEmulatorsViewModel;

        private void OnInstall(object sender, RoutedEventArgs e) => Model?.Install((sender as Control)?.DataContext as DownloadEmulatorRow);

        private void OnWebsite(object sender, RoutedEventArgs e) => Model?.OpenWebsite((sender as Control)?.DataContext as DownloadEmulatorRow);

        private void OnImport(object sender, RoutedEventArgs e) => Close(true);

        private void OnClose(object sender, RoutedEventArgs e) => Close(false);
    }
}
