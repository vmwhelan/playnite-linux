using Avalonia.Controls;
using Avalonia.Interactivity;
using Playnite.Common;
using Playnite.UI.ViewModels;

namespace Playnite.UI.Views
{
    public partial class AddonBrowserWindow : Window
    {
        public AddonBrowserWindow()
        {
            InitializeComponent();
        }

        /// <summary>Opens the browser (only now is the catalog contacted); true when something was installed.</summary>
        public static async System.Threading.Tasks.Task<bool> Open(Window owner, System.Collections.Generic.IEnumerable<string> installedIds)
        {
            var model = new AddonBrowserViewModel(new Playnite.Linux.Addons.AddonCatalog(Playnite.Linux.Addons.AddonCatalog.DefaultRoot), installedIds);
            var window = new AddonBrowserWindow { DataContext = model };
            var load = model.Load();
            await window.ShowDialog(owner);
            await load;
            return model.InstalledSome;
        }

        private AddonBrowserViewModel Model => DataContext as AddonBrowserViewModel;

        private void OnClose(object sender, RoutedEventArgs e) => Close();

        private void OnSource(object sender, RoutedEventArgs e)
        {
            var url = Model?.Selected?.Addon.SourceUrl;
            if (url != null && (url.StartsWith("https://") || url.StartsWith("http://")))
            {
                ProcessStarter.StartUrl(url);
            }
        }
    }
}
