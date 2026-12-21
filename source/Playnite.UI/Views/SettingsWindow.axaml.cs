using Avalonia.Controls;
using Avalonia.Interactivity;
using Playnite;
using Playnite.UI.ViewModels;

namespace Playnite.UI.Views
{
    public partial class SettingsWindow : Window
    {
        public SettingsWindow()
        {
            InitializeComponent();
            // Settings apply as they change; closing (any way) writes them to disk.
            Closed += (_, _) => Model?.Save();
        }

        private SettingsViewModel Model => DataContext as SettingsViewModel;

        private void OnAllowAgain(object sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is ImportExclusionItem item)
            {
                Model.AllowAgain(item);
            }
        }

        private void OnClose(object sender, RoutedEventArgs e) => Close();
    }
}
