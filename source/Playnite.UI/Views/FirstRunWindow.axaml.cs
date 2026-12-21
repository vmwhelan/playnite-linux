using Avalonia.Controls;
using Avalonia.Interactivity;
using Playnite.Common;
using Playnite.UI.ViewModels;

namespace Playnite.UI.Views
{
    /// <summary>First-time setup. Closes with true when finished (import now), false if closed early.</summary>
    public partial class FirstRunWindow : Window
    {
        public FirstRunWindow()
        {
            InitializeComponent();
        }

        private FirstRunViewModel Model => DataContext as FirstRunViewModel;

        private void OnNext(object sender, RoutedEventArgs e)
        {
            if (Model.IsFinish)
            {
                Close(Model.Finish());
                return;
            }

            Model.Next();
        }

        private void OnBack(object sender, RoutedEventArgs e) => Model.Back();

        private void OnOpenTwitch(object sender, RoutedEventArgs e) => ProcessStarter.StartUrl(FirstRunViewModel.TwitchConsoleUrl);

        private async void OnTestIgdb(object sender, RoutedEventArgs e) => await Model.TestIgdb();
    }
}
