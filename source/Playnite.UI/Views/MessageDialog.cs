using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Threading.Tasks;

namespace Playnite.UI.Views
{
    /// <summary>A small modal question with custom buttons; returns the chosen index, or -1 if closed.</summary>
    public static class MessageDialog
    {
        public static async Task<int> Show(Window owner, string title, string message, params string[] buttons)
        {
            var result = -1;
            var dialog = new Window
            {
                Title = title,
                Width = 460,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = (IBrush)owner.FindResource("PnPanel")
            };

            var buttonRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            for (var i = 0; i < buttons.Length; i++)
            {
                var index = i;
                var button = new Button { Content = buttons[i], MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
                if (i == 0)
                {
                    button.Classes.Add("accent");
                }

                button.Click += (_, _) =>
                {
                    result = index;
                    dialog.Close();
                };
                buttonRow.Children.Add(button);
            }

            dialog.Content = new StackPanel
            {
                Margin = new Thickness(24),
                Spacing = 20,
                Children =
                {
                    new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeight.Bold },
                    new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                    buttonRow
                }
            };

            await dialog.ShowDialog(owner);
            return result;
        }
    }
}
