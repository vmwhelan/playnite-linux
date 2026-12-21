using Avalonia.Controls;
using Avalonia.Interactivity;
using Playnite.UI.ViewModels;

namespace Playnite.UI.Views
{
    public partial class ScanConfigEditor : UserControl
    {
        public ScanConfigEditor()
        {
            InitializeComponent();
        }

        private async void OnBrowseFolder(object sender, RoutedEventArgs e)
        {
            if (DataContext is ScanConfigItem item && TopLevel.GetTopLevel(this) is TopLevel top)
            {
                item.Directory = await EditGameWindow.PickFolder(top, "Folder to scan for games") ?? item.Directory;
            }
        }
    }
}
