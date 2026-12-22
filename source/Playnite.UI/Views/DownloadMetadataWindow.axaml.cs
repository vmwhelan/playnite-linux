using Avalonia.Controls;
using Avalonia.Interactivity;
using Playnite.Metadata;
using Playnite.UI.ViewModels;

namespace Playnite.UI.Views
{
    /// <summary>Upstream's Download Metadata window; closes with the download's options, or null when cancelled.</summary>
    public partial class DownloadMetadataWindow : Window
    {
        public DownloadMetadataWindow()
        {
            InitializeComponent();
        }

        private DownloadMetadataViewModel Model => DataContext as DownloadMetadataViewModel;

        private void OnSelectAll(object sender, RoutedEventArgs e) => Model?.SetAll(true);

        private void OnSelectNone(object sender, RoutedEventArgs e) => Model?.SetAll(false);

        private void OnDownload(object sender, RoutedEventArgs e) => Close(Model?.Accept());

        private void OnCancel(object sender, RoutedEventArgs e) => Close((MetadataDownloadOptions)null);
    }
}
