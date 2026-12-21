using System.Linq;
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

namespace Playnite.UI.Views
{
    /// <summary>
    /// Upstream's "Set Category…": check the categories a game belongs to, or add a new one.
    /// Returns the checked category ids, or null if cancelled.
    /// </summary>
    public static class CategoryDialog
    {
        public static async Task<System.Collections.Generic.List<System.Guid>> Show(Window owner, Playnite.Database.GameDatabase database, System.Collections.Generic.IList<System.Guid> current)
        {
            System.Collections.Generic.List<System.Guid> result = null;
            var dialog = new Window
            {
                Title = "Set Category",
                Width = 380,
                Height = 480,
                CanResize = true,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = (IBrush)owner.FindResource("PnPanel")
            };

            var list = new StackPanel { Spacing = 2 };
            CheckBox AddRow(Playnite.SDK.Models.Category category, bool isChecked)
            {
                var box = new CheckBox { Content = category.Name, IsChecked = isChecked, Tag = category.Id };
                list.Children.Add(box);
                return box;
            }

            foreach (var category in database.Categories.OrderBy(a => a.Name, System.StringComparer.CurrentCultureIgnoreCase))
            {
                AddRow(category, current.Contains(category.Id));
            }

            var empty = new TextBlock { Text = "No categories yet. Add one below.", Opacity = 0.7, IsVisible = list.Children.Count == 0 };
            var newName = new TextBox { PlaceholderText = "New category" };
            var add = new Button { Content = "Add" };
            void AddNew()
            {
                var name = newName.Text?.Trim();
                if (string.IsNullOrEmpty(name))
                {
                    return;
                }

                var existing = list.Children.OfType<CheckBox>().FirstOrDefault(a => string.Equals(a.Content as string, name, System.StringComparison.CurrentCultureIgnoreCase));
                if (existing != null)
                {
                    existing.IsChecked = true;
                }
                else
                {
                    AddRow(database.Categories.Add(name), true);
                }

                empty.IsVisible = false;
                newName.Text = string.Empty;
            }

            add.Click += (_, _) => AddNew();
            newName.KeyDown += (_, e) =>
            {
                if (e.Key == Avalonia.Input.Key.Enter)
                {
                    AddNew();
                    e.Handled = true;
                }
            };

            var ok = new Button { Content = "OK", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
            ok.Classes.Add("accent");
            ok.Click += (_, _) =>
            {
                result = list.Children.OfType<CheckBox>().Where(a => a.IsChecked == true).Select(a => (System.Guid)a.Tag).ToList();
                dialog.Close();
            };
            var cancel = new Button { Content = "Cancel", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsCancel = true };
            cancel.Click += (_, _) => dialog.Close();

            var addRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            DockPanel.SetDock(add, Dock.Right);
            add.Margin = new Thickness(8, 0, 0, 0);
            addRow.Children.Add(add);
            addRow.Children.Add(newName);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);

            var root = new DockPanel { Margin = new Thickness(20) };
            DockPanel.SetDock(buttons, Dock.Bottom);
            DockPanel.SetDock(addRow, Dock.Bottom);
            DockPanel.SetDock(empty, Dock.Top);
            root.Children.Add(buttons);
            root.Children.Add(addRow);
            root.Children.Add(empty);
            root.Children.Add(new ScrollViewer { Content = list });
            dialog.Content = root;

            await dialog.ShowDialog(owner);
            return result;
        }
    }
}

namespace Playnite.UI.Views
{
    /// <summary>Asks for one line of text; null if cancelled.</summary>
    public static class TextPrompt
    {
        public static async Task<string> Show(Window owner, string title, string label, string initial = null)
        {
            string result = null;
            var dialog = new Window
            {
                Title = title ?? label,
                Width = 520,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = (IBrush)owner.FindResource("PnPanel")
            };
            var box = new TextBox { Text = initial };
            var ok = new Button { Content = "OK", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
            ok.Classes.Add("accent");
            ok.Click += (_, _) =>
            {
                result = box.Text;
                dialog.Close();
            };
            var cancel = new Button { Content = "Cancel", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsCancel = true };
            cancel.Click += (_, _) => dialog.Close();
            dialog.Content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = label },
                    box,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } }
                }
            };
            dialog.Opened += (_, _) =>
            {
                box.Focus();
                box.SelectAll();
            };
            await dialog.ShowDialog(owner);
            return result;
        }
    }
}
