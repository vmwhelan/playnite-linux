using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Playnite.UI.ViewModels;

namespace Playnite.UI.Views
{
    /// <summary>Upstream's search window: typing stays in the box, arrows move the selection, Enter acts.</summary>
    public partial class SearchWindow : Window
    {
        public SearchWindow()
        {
            InitializeComponent();
            AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
            Opened += (_, _) => SearchBox.Focus();
        }

        private SearchViewModel Model => DataContext as SearchViewModel;

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (Model == null)
            {
                return;
            }

            switch (e.Key)
            {
                case Key.Down:
                    Model.Move(1);
                    break;
                case Key.Up:
                    Model.Move(-1);
                    break;
                case Key.PageDown:
                    Model.Move(8);
                    break;
                case Key.PageUp:
                    Model.Move(-8);
                    break;
                case Key.Escape:
                    Close();
                    break;
                case Key.Enter:
                    Act(e.KeyModifiers.HasFlag(KeyModifiers.Shift), e.KeyModifiers.HasFlag(KeyModifiers.Control));
                    break;
                default:
                    return;
            }

            e.Handled = true;
            if (Model.SelectedResult != null)
            {
                ResultList.ScrollIntoView(Model.SelectedResult);
            }
        }

        private void Act(bool secondary, bool edit)
        {
            var model = Model;
            // Close first: the action may open the editor or start a game.
            Close();
            model?.Activate(secondary, edit);
        }

        private void OnResultDoubleTapped(object sender, TappedEventArgs e) => Act(false, false);
    }
}
