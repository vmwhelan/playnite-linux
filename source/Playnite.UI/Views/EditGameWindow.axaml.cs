using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Playnite.UI.ViewModels;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Playnite.UI.Views
{
    public partial class EditGameWindow : Window
    {
        public EditGameWindow()
        {
            InitializeComponent();
            Opened += (_, _) => NameBox.Focus();
        }

        private EditGameViewModel Model => (EditGameViewModel)DataContext;

        public static readonly FilePickerFileType ImageFiles = new("Images") { Patterns = new[] { "*.jpg", "*.jpeg", "*.png", "*.webp", "*.bmp" } };

        /// <summary>Asks for one local file; null if cancelled.</summary>
        public static async Task<string> PickFile(TopLevel owner, string title, IReadOnlyList<FilePickerFileType> types = null)
        {
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                FileTypeFilter = types
            });
            return files.FirstOrDefault()?.TryGetLocalPath();
        }

        private async void OnBrowseInstallDir(object sender, RoutedEventArgs e)
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Install folder", AllowMultiple = false });
            var path = folders.FirstOrDefault()?.TryGetLocalPath();
            if (path != null)
            {
                Model.InstallDirectory = path;
            }
        }

        private async void OnBrowseProgram(object sender, RoutedEventArgs e)
        {
            var path = await PickFile(this, "Program to run");
            if (path != null)
            {
                Model.ActionPath = path;
            }
        }

        private async void OnChooseCover(object sender, RoutedEventArgs e)
        {
            Model.NewCoverPath = await PickFile(this, "Cover image", new[] { ImageFiles }) ?? Model.NewCoverPath;
        }

        private async void OnChooseBackground(object sender, RoutedEventArgs e)
        {
            Model.NewBackgroundPath = await PickFile(this, "Background image", new[] { ImageFiles }) ?? Model.NewBackgroundPath;
        }

        private void OnSave(object sender, RoutedEventArgs e)
        {
            try
            {
                Model.Save();
                Close(true);
            }
            catch (Exception ex)
            {
                ErrorText.Text = $"Couldn't save: {ex.Message}";
                ErrorText.IsVisible = true;
            }
        }

        private void OnCancel(object sender, RoutedEventArgs e) => Close(false);
    }
}
