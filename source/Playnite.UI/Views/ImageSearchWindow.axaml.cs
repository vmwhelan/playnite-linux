using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Playnite.Linux;
using Playnite.UI.ViewModels;

namespace Playnite.UI.Views
{
    /// <summary>Closes with the chosen image, or null.</summary>
    public partial class ImageSearchWindow : Window
    {
        public ImageSearchWindow()
        {
            InitializeComponent();
            Opened += async (_, _) =>
            {
                SearchBox.Focus();
                SearchBox.CaretIndex = SearchBox.Text?.Length ?? 0;
                await Model.Search();
            };
            SearchBox.KeyDown += async (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    await Model.Search();
                }
            };
            ResultList.DoubleTapped += (_, e) =>
            {
                if ((e.Source as Control)?.DataContext is WebImageRow)
                {
                    OnUse(this, null);
                }
            };
            Closed += (_, _) => Model?.Cancel();
        }

        private ImageSearchViewModel Model => DataContext as ImageSearchViewModel;

        private async void OnSearch(object sender, RoutedEventArgs e) => await Model.Search();

        private void OnUse(object sender, RoutedEventArgs e)
        {
            if (Model?.SelectedResult != null)
            {
                Close(Model.SelectedResult.Image);
            }
        }

        private void OnCancel(object sender, RoutedEventArgs e) => Close(null);
    }
}
