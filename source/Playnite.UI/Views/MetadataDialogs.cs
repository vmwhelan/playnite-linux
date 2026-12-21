using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Playnite.Metadata;
using Playnite.UI.ViewModels;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite.UI.Views
{
    /// <summary>
    /// Upstream's "Select Item" window: search a metadata source by name and pick the right game.
    /// Results show "Name (Year)" over "Platforms - Developers".
    /// </summary>
    public static class SelectItemDialog
    {
        /// <param name="search">Runs off the UI thread.</param>
        /// <param name="preferredId">The automatic match, shown first and selected; may be null.</param>
        public static async Task<MetadataSearchResult> Show(Window owner, string title, string query,
            Func<string, CancellationToken, List<MetadataSearchResult>> search, Func<CancellationToken, string> preferredId = null)
        {
            var dialog = Create(title, query, search, preferredId);
            await dialog.Window.ShowDialog(owner);
            return dialog.Result;
        }

        /// <summary>The window, not shown (the snapshot tests render it).</summary>
        public static DialogResult<MetadataSearchResult> Create(string title, string query,
            Func<string, CancellationToken, List<MetadataSearchResult>> search, Func<CancellationToken, string> preferredId = null)
        {
            var output = new DialogResult<MetadataSearchResult>();
            var cancel = new CancellationTokenSource();
            var items = new ObservableCollection<MetadataSearchResult>();
            var dialog = new Window
            {
                Title = title,
                Width = 620,
                Height = 560,
                MinWidth = 420,
                MinHeight = 320,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = DialogResult.Brush("PnPanel")
            };

            var box = new TextBox { Text = query, Watermark = "Game name" };
            var searchButton = new Button { Content = "Search", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
            var status = new TextBlock { Foreground = DialogResult.Brush("PnTextDim"), Margin = new Thickness(2, 0) };
            var list = new ListBox
            {
                ItemsSource = items,
                Background = DialogResult.Brush("PnBackground"),
                ItemTemplate = new FuncDataTemplate<MetadataSearchResult>((item, _) => new StackPanel
                {
                    Margin = new Thickness(4, 3),
                    Children =
                    {
                        new TextBlock { [!TextBlock.TextProperty] = new Binding(nameof(MetadataSearchResult.Title)), FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock
                        {
                            [!TextBlock.TextProperty] = new Binding(nameof(MetadataSearchResult.Details)),
                            Opacity = 0.65,
                            TextTrimming = TextTrimming.CharacterEllipsis
                        }
                    }
                })
            };
            var select = new Button { Content = "Select", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsEnabled = false };
            select.Classes.Add("accent");
            var cancelButton = new Button { Content = "Cancel", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsCancel = true };

            var busy = false;
            async Task RunSearch()
            {
                if (busy)
                {
                    return;
                }

                busy = true;
                searchButton.IsEnabled = false;
                status.Text = "Searching…";
                items.Clear();
                var text = box.Text ?? string.Empty;
                try
                {
                    var (found, preferred) = await Task.Run(() =>
                    {
                        var r = search(text, cancel.Token) ?? new List<MetadataSearchResult>();
                        string p = null;
                        try
                        {
                            p = preferredId?.Invoke(cancel.Token);
                        }
                        catch (Exception e) when (e is not OperationCanceledException)
                        {
                        }

                        return (r, p);
                    }, cancel.Token);

                    // The current match first, as the item to confirm.
                    var match = preferred == null ? null : found.FirstOrDefault(a => a.Id == preferred);
                    foreach (var item in match == null ? found : found.Where(a => a != match).Prepend(match))
                    {
                        items.Add(item);
                    }

                    status.Text = items.Count == 0 ? "Nothing found. Try fewer or different words." : match != null ? "The current match is first." : string.Empty;
                    if (items.Count > 0)
                    {
                        list.SelectedIndex = 0;
                    }
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception e)
                {
                    status.Text = $"Search failed: {e.Message}";
                }
                finally
                {
                    busy = false;
                    searchButton.IsEnabled = true;
                }
            }

            // Later searches only use the typed text, not the automatic match.
            searchButton.Click += async (_, _) =>
            {
                preferredId = null;
                await RunSearch();
            };
            box.KeyDown += async (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    preferredId = null;
                    await RunSearch();
                }
            };
            list.SelectionChanged += (_, _) => select.IsEnabled = list.SelectedItem != null;
            void Choose()
            {
                if (list.SelectedItem is MetadataSearchResult chosen)
                {
                    output.Result = chosen;
                    dialog.Close();
                }
            }

            select.Click += (_, _) => Choose();
            list.DoubleTapped += (_, _) => Choose();
            cancelButton.Click += (_, _) => dialog.Close();
            dialog.Closed += (_, _) =>
            {
                cancel.Cancel();
                cancel.Dispose();
            };

            var top = new DockPanel { Children = { searchButton, box } };
            DockPanel.SetDock(searchButton, Dock.Right);
            searchButton.Margin = new Thickness(8, 0, 0, 0);
            var bottom = new DockPanel
            {
                Children =
                {
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { select, cancelButton } },
                    status
                }
            };
            DockPanel.SetDock(bottom.Children[0], Dock.Right);
            status.VerticalAlignment = VerticalAlignment.Center;

            var root = new DockPanel { Margin = new Thickness(14) };
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(bottom, Dock.Bottom);
            top.Margin = new Thickness(0, 0, 0, 10);
            bottom.Margin = new Thickness(0, 10, 0, 0);
            root.Children.Add(top);
            root.Children.Add(bottom);
            root.Children.Add(list);
            dialog.Content = root;
            dialog.Opened += async (_, _) =>
            {
                box.Focus();
                await RunSearch();
            };
            output.Window = dialog;
            return output;
        }
    }

    /// <summary>
    /// Upstream's metadata comparison: for each field that already holds something different,
    /// choose the current or the downloaded value.
    /// </summary>
    public static class MetadataCompareDialog
    {
        /// <returns>False when cancelled.</returns>
        public static async Task<bool> Show(Window owner, string sourceName, IList<MetadataChange> conflicts)
        {
            var dialog = Create(sourceName, conflicts);
            await dialog.Window.ShowDialog(owner);
            return dialog.Result;
        }

        public static DialogResult<bool> Create(string sourceName, IList<MetadataChange> conflicts)
        {
            var output = new DialogResult<bool>();
            var dialog = new Window
            {
                Title = $"Metadata from {sourceName}",
                Width = 820,
                Height = 640,
                MinWidth = 520,
                MinHeight = 300,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = DialogResult.Brush("PnPanel")
            };

            var rows = new StackPanel { Spacing = 12 };
            foreach (var change in conflicts)
            {
                var group = Guid.NewGuid().ToString();
                Control Option(bool isNew)
                {
                    Control content = change.HasImages
                        ? new StackPanel
                        {
                            Spacing = 4,
                            Children =
                            {
                                new TextBlock { Text = isNew ? "New" : "Current", Opacity = 0.65 },
                                new Image { Source = isNew ? change.NewImage : change.CurrentImage, MaxHeight = 160, MaxWidth = 300, HorizontalAlignment = HorizontalAlignment.Left }
                            }
                        }
                        : new TextBlock { Text = isNew ? change.NewText : change.CurrentText, TextWrapping = TextWrapping.Wrap, MaxHeight = 120 };
                    var radio = new RadioButton
                    {
                        GroupName = group,
                        Content = content,
                        VerticalAlignment = VerticalAlignment.Top,
                        [!RadioButton.IsCheckedProperty] = new Binding(isNew ? nameof(MetadataChange.UseNew) : nameof(MetadataChange.UseCurrent)) { Mode = BindingMode.TwoWay }
                    };
                    radio.DataContext = change;
                    return radio;
                }

                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 16 };
                var current = Option(false);
                var fresh = Option(true);
                Grid.SetColumn(fresh, 1);
                grid.Children.Add(current);
                grid.Children.Add(fresh);
                rows.Children.Add(new StackPanel
                {
                    Spacing = 4,
                    Children =
                    {
                        new TextBlock { Text = change.Title, FontWeight = FontWeight.SemiBold },
                        grid
                    }
                });
            }

            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 16, Margin = new Thickness(0, 0, 18, 8) };
            var currentHeader = new TextBlock { Text = "Current", Opacity = 0.65 };
            var newHeader = new TextBlock { Text = "New", Opacity = 0.65 };
            Grid.SetColumn(newHeader, 1);
            header.Children.Add(currentHeader);
            header.Children.Add(newHeader);

            var allCurrent = new Button { Content = "Keep all current" };
            allCurrent.Click += (_, _) => { foreach (var c in conflicts) { c.UseNew = false; } };
            var allNew = new Button { Content = "Use all new" };
            allNew.Click += (_, _) => { foreach (var c in conflicts) { c.UseNew = true; } };
            var ok = new Button { Content = "OK", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true };
            ok.Classes.Add("accent");
            ok.Click += (_, _) =>
            {
                output.Result = true;
                dialog.Close();
            };
            var cancel = new Button { Content = "Cancel", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, IsCancel = true };
            cancel.Click += (_, _) => dialog.Close();

            var bottom = new DockPanel
            {
                Margin = new Thickness(0, 12, 0, 0),
                Children =
                {
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { ok, cancel } },
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { allCurrent, allNew } }
                }
            };
            DockPanel.SetDock(bottom.Children[0], Dock.Right);

            var intro = new TextBlock
            {
                Text = "These fields already have a value. Choose which to keep; empty fields are filled in either way.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            };
            var root = new DockPanel { Margin = new Thickness(14) };
            DockPanel.SetDock(intro, Dock.Top);
            DockPanel.SetDock(header, Dock.Top);
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(intro);
            root.Children.Add(header);
            root.Children.Add(bottom);
            root.Children.Add(new ScrollViewer { Content = rows, Padding = new Thickness(0, 0, 18, 0) });
            dialog.Content = root;
            output.Window = dialog;
            return output;
        }
    }

    public sealed class DialogResult<T>
    {
        public Window Window { get; set; }
        public T Result { get; set; }
    }

    internal static class DialogResult
    {
        public static IBrush Brush(string key) =>
            Application.Current != null && Application.Current.TryGetResource(key, null, out var value) && value is IBrush brush ? brush : Brushes.Transparent;
    }
}
