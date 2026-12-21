using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Playnite.UI.ViewModels;

namespace Playnite.UI.Views
{
    public partial class StatisticsView : UserControl
    {
        public StatisticsView()
        {
            AvaloniaXamlLoader.Load(this);
        }

        /// <summary>A most-played game: back to the library with it selected, as upstream.</summary>
        private void OnGame(object sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is StatItem { Game: { } game } &&
                TopLevel.GetTopLevel(this)?.DataContext is DesktopViewModel desktop)
            {
                desktop.ShowGame(game);
            }
        }
    }
}
