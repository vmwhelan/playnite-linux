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
        public static Task<int> Show(Window owner, string title, string message, params string[] buttons) =>
            Show(owner, title, message, System.Array.Empty<TextPrompt.Toggle>(), buttons);

        /// <summary>As <see cref="Show(Window, string, string, string[])"/>, with check boxes under the message (read their Value after).</summary>
        public static async Task<int> Show(Window owner, string title, string message, TextPrompt.Toggle[] toggles, params string[] buttons)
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

            var checks = (toggles ?? System.Array.Empty<TextPrompt.Toggle>()).Select(a => new CheckBox { Content = a.Text, IsChecked = a.Value, Tag = a }).ToList();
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
                    foreach (var check in checks)
                    {
                        ((TextPrompt.Toggle)check.Tag).Value = check.IsChecked == true;
                    }

                    dialog.Close();
                };
                buttonRow.Children.Add(button);
            }

            var panel = new StackPanel
            {
                Margin = new Thickness(24),
                Spacing = 20,
                Children =
                {
                    new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeight.Bold },
                    new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }
                }
            };
            if (checks.Count > 0)
            {
                var checkPanel = new StackPanel { Spacing = 4 };
                checkPanel.Children.AddRange(checks);
                panel.Children.Add(checkPanel);
            }

            panel.Children.Add(buttonRow);
            dialog.Content = panel;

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
            var change = await ShowMany(owner, database, new[] { current });
            return change == null ? null : change.Value.Add.ToList();
        }

        /// <summary>
        /// Several games: a category some of them have starts partly checked and is left alone unless changed.
        /// Returns the categories to add to every game and to remove from every game; null if cancelled.
        /// </summary>
        public static async Task<(System.Collections.Generic.List<System.Guid> Add, System.Collections.Generic.List<System.Guid> Remove)?> ShowMany(
            Window owner, Playnite.Database.GameDatabase database, System.Collections.Generic.IReadOnlyCollection<System.Collections.Generic.IList<System.Guid>> currents)
        {
            (System.Collections.Generic.List<System.Guid>, System.Collections.Generic.List<System.Guid>)? result = null;
            int Having(System.Guid id) => currents.Count(c => c?.Contains(id) == true);
            var dialog = new Window
            {
                Title = currents.Count > 1 ? $"Set Category ({currents.Count} games)" : "Set Category",
                Width = 380,
                Height = 480,
                CanResize = true,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = (IBrush)owner.FindResource("PnPanel")
            };

            var list = new StackPanel { Spacing = 2 };
            CheckBox AddRow(Playnite.SDK.Models.Category category, bool? isChecked)
            {
                // Partly checked boxes cycle through "some" too, so they can be put back as they were.
                var box = new CheckBox { Content = category.Name, IsChecked = isChecked, IsThreeState = isChecked == null, Tag = category.Id };
                list.Children.Add(box);
                return box;
            }

            foreach (var category in database.Categories.OrderBy(a => a.Name, System.StringComparer.CurrentCultureIgnoreCase))
            {
                var having = Having(category.Id);
                AddRow(category, having == 0 ? false : having == currents.Count ? true : null);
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
                var boxes = list.Children.OfType<CheckBox>().ToList();
                result = (boxes.Where(a => a.IsChecked == true).Select(a => (System.Guid)a.Tag).ToList(),
                    boxes.Where(a => a.IsChecked == false).Select(a => (System.Guid)a.Tag).ToList());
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
        /// <summary>A check box under the text box (upstream's MessageBoxToggle); read Value after.</summary>
        public sealed class Toggle
        {
            public Toggle(string text, bool value)
            {
                Text = text;
                Value = value;
            }

            public string Text { get; }
            public bool Value { get; set; }
        }

        public static async Task<string> Show(Window owner, string title, string label, string initial = null, params Toggle[] toggles)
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
            var checks = (toggles ?? System.Array.Empty<Toggle>()).Select(a => new CheckBox { Content = a.Text, IsChecked = a.Value, Tag = a }).ToList();
            var ok = new Button { Content = "OK", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
            ok.Classes.Add("accent");
            ok.Click += (_, _) =>
            {
                result = box.Text;
                foreach (var check in checks)
                {
                    ((Toggle)check.Tag).Value = check.IsChecked == true;
                }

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
                    new StackPanel { Spacing = 4, IsVisible = checks.Count > 0, Children = { } },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } }
                }
            };
            ((StackPanel)((StackPanel)dialog.Content).Children[2]).Children.AddRange(checks);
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
