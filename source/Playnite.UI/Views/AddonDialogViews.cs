using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite.UI.Views
{
    /// <summary>Upstream's ChooseItemWithSearch: a list (with a search box when the add-on can search); null if cancelled.</summary>
    public static class ItemPicker
    {
        public static async Task<GenericItemOption> Show(Window owner, string title, List<GenericItemOption> items, Func<string, List<GenericItemOption>> search, string defaultSearch)
        {
            GenericItemOption result = null;
            var dialog = new Window
            {
                Title = title,
                Width = 560,
                Height = 520,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = (IBrush)owner.FindResource("PnPanel")
            };

            var list = new ListBox { ItemsSource = items };
            list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<GenericItemOption>((item, _) => new StackPanel
            {
                Margin = new Thickness(4, 2),
                Children =
                {
                    new TextBlock { Text = item?.Name, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = item?.Description, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, IsVisible = !string.IsNullOrEmpty(item?.Description) }
                }
            });
            var box = new TextBox { Text = defaultSearch, Watermark = "Search", IsVisible = search != null };
            var status = new TextBlock { Opacity = 0.7 };
            async Task RunSearch()
            {
                status.Text = "Searching…";
                var text = box.Text;
                try
                {
                    var found = await Task.Run(() => search(text));
                    list.ItemsSource = found ?? new List<GenericItemOption>();
                    status.Text = found?.Count > 0 ? null : "Nothing found.";
                }
                catch (Exception e)
                {
                    status.Text = $"The search failed: {e.Message}";
                }
            }

            var searchButton = new Button { Content = "Search", IsVisible = search != null };
            searchButton.Click += async (_, _) => await RunSearch();
            box.KeyDown += async (_, e) =>
            {
                if (e.Key == Avalonia.Input.Key.Enter)
                {
                    e.Handled = true;
                    await RunSearch();
                }
            };

            var ok = new Button { Content = "OK", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
            ok.Classes.Add("accent");
            ok.Click += (_, _) =>
            {
                result = list.SelectedItem as GenericItemOption;
                dialog.Close();
            };
            list.DoubleTapped += (_, _) =>
            {
                result = list.SelectedItem as GenericItemOption;
                dialog.Close();
            };
            var cancel = new Button { Content = "Cancel", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsCancel = true };
            cancel.Click += (_, _) => dialog.Close();

            var searchRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, IsVisible = search != null };
            searchRow.Children.Add(box);
            Grid.SetColumn(searchButton, 1);
            searchRow.Children.Add(searchButton);

            var root = new DockPanel { Margin = new Thickness(20) };
            var top = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 10), Children = { searchRow, status } };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Children = { ok, cancel } };
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(top);
            root.Children.Add(buttons);
            root.Children.Add(list);
            dialog.Content = root;
            dialog.Opened += async (_, _) =>
            {
                if (search != null && !string.IsNullOrWhiteSpace(defaultSearch) && (items == null || items.Count == 0))
                {
                    await RunSearch();
                }
            };

            await dialog.ShowDialog(owner);
            return result;
        }
    }

    /// <summary>Upstream's global progress: the add-on's work runs in the background under a progress window.</summary>
    public static class ProgressDialog
    {
        public static async Task<GlobalProgressResult> Run(Window owner, Func<GlobalProgressActionArgs, Task> action, GlobalProgressOptions options)
        {
            using var cts = new CancellationTokenSource();
            var args = new GlobalProgressActionArgs(SynchronizationContext.Current, Dispatcher.UIThread, cts.Token)
            {
                Text = options.Text,
                IsIndeterminate = options.IsIndeterminate
            };

            var work = Task.Run(async () => await action(args));
            Window dialog = null;
            if (owner != null)
            {
                var text = new TextBlock { Text = args.Text, TextWrapping = TextWrapping.Wrap };
                var bar = new ProgressBar { IsIndeterminate = args.IsIndeterminate, Maximum = Math.Max(1, args.ProgressMaxValue), Value = args.CurrentProgressValue, MinHeight = 6 };
                args.PropertyChanged += (_, _) => Dispatcher.UIThread.Post(() =>
                {
                    text.Text = args.Text;
                    bar.IsIndeterminate = args.IsIndeterminate;
                    bar.Maximum = Math.Max(1, args.ProgressMaxValue);
                    bar.Value = args.CurrentProgressValue;
                });
                var cancel = new Button { Content = "Cancel", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, IsVisible = options.Cancelable };
                cancel.Click += (_, _) =>
                {
                    cancel.IsEnabled = false;
                    cts.Cancel();
                };
                dialog = new Window
                {
                    Title = "Playnite",
                    Width = 460,
                    SizeToContent = SizeToContent.Height,
                    CanResize = false,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Background = (IBrush)owner.FindResource("PnPanel"),
                    Content = new StackPanel { Margin = new Thickness(24), Spacing = 16, Children = { text, bar, cancel } }
                };
                // The window can't be closed by hand while the work runs.
                var done = false;
                dialog.Closing += (_, e) => e.Cancel = !done;
                _ = work.ContinueWith(_ => Dispatcher.UIThread.Post(() =>
                {
                    done = true;
                    dialog.Close();
                }), TaskScheduler.Default);
                await dialog.ShowDialog(owner);
            }

            try
            {
                await work;
                return new GlobalProgressResult(true, cts.IsCancellationRequested, null);
            }
            catch (OperationCanceledException e)
            {
                return new GlobalProgressResult(false, true, e);
            }
            catch (Exception e)
            {
                LogManager.GetLogger().Error(e, "An add-on's background work failed.");
                return new GlobalProgressResult(false, cts.IsCancellationRequested, e);
            }
        }
    }
}

namespace Playnite.UI.Views
{
    /// <summary>Add-ons' menu entries as menu items: MenuSection "A|B" nests them in submenus, "-" as the text is a separator.</summary>
    public static class AddonMenuBuilder
    {
        public static List<Control> Build<T>(IEnumerable<T> entries, Action<T> run) where T : Playnite.SDK.Plugins.PluginMenuItem
        {
            var root = new List<Control>();
            var submenus = new Dictionary<string, MenuItem>();
            foreach (var entry in entries)
            {
                MenuItem parent = null;
                var path = string.Empty;
                foreach (var part in (entry.MenuSection ?? string.Empty).TrimStart('@').Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    path += "|" + part;
                    if (!submenus.TryGetValue(path, out var submenu))
                    {
                        submenu = new MenuItem { Header = part.Replace("_", "__") };
                        submenus[path] = submenu;
                        if (parent == null)
                        {
                            root.Add(submenu);
                        }
                        else
                        {
                            parent.Items.Add(submenu);
                        }
                    }

                    parent = submenu;
                }

                var item = Item(entry, run);
                if (parent == null)
                {
                    root.Add(item);
                }
                else
                {
                    parent.Items.Add(item);
                }
            }

            return root;
        }

        private static Control Item<T>(T entry, Action<T> run) where T : Playnite.SDK.Plugins.PluginMenuItem
        {
            if (entry.Description == "-")
            {
                return new Separator();
            }

            var item = new MenuItem { Header = (entry.Description ?? string.Empty).Replace("_", "__") };
            item.Click += (_, _) => run(entry);
            return item;
        }
    }
}

namespace Playnite.UI.Views
{
    /// <summary>An add-on item's icon: a control it made, an image file, an icon-font glyph, or its title's first letter.</summary>
    public static class AddonIcons
    {
        public static Control Create(object icon, string title, double size)
        {
            switch (icon)
            {
                case Control control when control.Parent == null:
                    return control;
                case string path when path.Length > 2 && System.IO.File.Exists(path):
                    try
                    {
                        return new Image { Source = new Avalonia.Media.Imaging.Bitmap(path), Width = size, Height = size };
                    }
                    catch (Exception)
                    {
                        break;
                    }
                case string glyph when glyph.Length is 1 or 2:
                    var text = new TextBlock { Text = glyph, FontSize = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    text.Classes.Add("icon");
                    return text;
            }

            return new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(title) ? "?" : title.Trim().Substring(0, 1).ToUpperInvariant(),
                FontSize = size * 0.8,
                FontWeight = FontWeight.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }
    }
}
