using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Playnite.UI.ViewModels;
using System.Linq;

namespace Playnite.UI.Views
{
    public partial class SoftwareToolsWindow : Window
    {
        public SoftwareToolsWindow()
        {
            InitializeComponent();
        }

        private SoftwareToolsViewModel Model => DataContext as SoftwareToolsViewModel;

        private void OnAdd(object sender, RoutedEventArgs e) => Model.AddTool();

        private void OnRemove(object sender, RoutedEventArgs e) => Model.RemoveTool();

        private async void OnBrowse(object sender, RoutedEventArgs e)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose the program", AllowMultiple = false });
            var path = files.FirstOrDefault()?.TryGetLocalPath();
            if (path != null && Model.SelectedTool != null)
            {
                Model.SelectedTool.Path = path;
                if (Model.SelectedTool.Name == "New tool")
                {
                    Model.SelectedTool.Name = System.IO.Path.GetFileNameWithoutExtension(path);
                }
            }
        }

        private void OnSave(object sender, RoutedEventArgs e)
        {
            Model.Save();
            Close(true);
        }

        private void OnCancel(object sender, RoutedEventArgs e) => Close(false);
    }
}
