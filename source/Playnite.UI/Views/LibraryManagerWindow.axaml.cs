using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Playnite.UI.ViewModels;
using System.Collections.Generic;
using System.Linq;

namespace Playnite.UI.Views
{
    /// <summary>Upstream's Library Manager, plus merging values (two spellings of a genre, a company under two names).</summary>
    public partial class LibraryManagerWindow : Window
    {
        public LibraryManagerWindow()
        {
            InitializeComponent();
        }

        private LibraryManagerViewModel Model => DataContext as LibraryManagerViewModel;

        private static (ManagerField Field, List<ManagerItem> Selected) Context(object sender)
        {
            var root = (sender as Control)?.GetVisualAncestors().OfType<DockPanel>().FirstOrDefault(a => a.Classes.Contains("managertab"));
            var list = root?.GetVisualDescendants().OfType<ListBox>().FirstOrDefault();
            return (root?.DataContext as ManagerField, list?.SelectedItems?.OfType<ManagerItem>().ToList() ?? new List<ManagerItem>());
        }

        private static string Singular(ManagerField field) => field.Title switch
        {
            "Companies" => "company",
            "Series" => "series",
            "Categories" => "category",
            "Completion Statuses" => "completion status",
            _ => field.Title.TrimEnd('s').ToLowerInvariant()
        };

        private async void OnAdd(object sender, RoutedEventArgs e)
        {
            var (field, _) = Context(sender);
            if (field == null)
            {
                return;
            }

            var name = await TextPrompt.Show(this, $"Add {Singular(field)}", "Name");
            if (!string.IsNullOrWhiteSpace(name) && !field.Add(name))
            {
                await MessageDialog.Show(this, "Already exists", $"There's already a {Singular(field)} named \"{name.Trim()}\".", "OK");
            }
        }

        private void OnItemDoubleTapped(object sender, Avalonia.Input.TappedEventArgs e)
        {
            if ((e.Source as Control)?.DataContext is ManagerItem)
            {
                OnRename(sender, e);
            }
        }

        private async void OnRename(object sender, RoutedEventArgs e)
        {
            var (field, selected) = Context(sender);
            if (field == null || selected.Count != 1)
            {
                if (field != null)
                {
                    await MessageDialog.Show(this, "Rename", "Select one value to rename.", "OK");
                }

                return;
            }

            var item = selected[0];
            var name = await TextPrompt.Show(this, $"Rename {Singular(field)}", "New name", item.Name);
            if (string.IsNullOrWhiteSpace(name) || name.Trim() == item.Name)
            {
                return;
            }

            if (!field.Rename(item, name))
            {
                // Upstream refuses a name that's taken; here it offers to merge the two.
                var existing = field.FindByName(name, item.Id);
                if (existing != null && await MessageDialog.Show(this, "Merge?",
                        $"There's already a {Singular(field)} named \"{existing.Name}\". Merge \"{item.Name}\" into it? Games with \"{item.Name}\" get \"{existing.Name}\" instead.",
                        "Merge", "Cancel") == 0)
                {
                    field.Merge(new[] { item }, existing);
                }
            }
        }

        private async void OnMerge(object sender, RoutedEventArgs e)
        {
            var (field, selected) = Context(sender);
            if (field == null)
            {
                return;
            }

            if (selected.Count < 2)
            {
                await MessageDialog.Show(this, "Merge", "Select two or more values to merge (Ctrl or Shift-click).", "OK");
                return;
            }

            var biggest = selected.OrderByDescending(a => a.Count).First();
            var name = await TextPrompt.Show(this, $"Merge {selected.Count} values",
                $"Merge {string.Join(", ", selected.Select(a => a.Name))} into one {Singular(field)} named:", biggest.Name);
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            // Into one of the selected values, an existing one, or the most used one renamed.
            var into = selected.FirstOrDefault(a => string.Equals(a.Name, name.Trim(), System.StringComparison.CurrentCultureIgnoreCase))
                ?? field.FindByName(name);
            if (into == null)
            {
                field.Rename(biggest, name);
                into = biggest;
            }

            var games = field.Merge(selected.Append(into), into);
            Title = $"Library Manager — merged {selected.Count} values, {games} games updated";
        }

        private async void OnRemove(object sender, RoutedEventArgs e)
        {
            var (field, selected) = Context(sender);
            if (field == null || selected.Count == 0)
            {
                return;
            }

            var games = selected.Sum(a => a.Count);
            var what = selected.Count == 1 ? $"\"{selected[0].Name}\"" : $"{selected.Count} values";
            var message = games == 0
                ? $"Remove {what}? No game uses {(selected.Count == 1 ? "it" : "them")}."
                : $"Remove {what}? {(selected.Count == 1 ? "It" : "They")} will be taken off the games that have {(selected.Count == 1 ? "it" : "them")}.";
            if (await MessageDialog.Show(this, "Remove?", message, "Remove", "Cancel") == 0)
            {
                field.Remove(selected);
            }
        }

        private async void OnRemoveUnused(object sender, RoutedEventArgs e)
        {
            var (field, _) = Context(sender);
            if (field == null)
            {
                return;
            }

            var unused = field.Unused();
            if (unused.Count == 0)
            {
                await MessageDialog.Show(this, "Remove Unused", "No unused values: every one is used by a game.", "OK");
                return;
            }

            var names = string.Join(", ", unused.Take(12).Select(a => a.Name)) + (unused.Count > 12 ? $" and {unused.Count - 12} more" : string.Empty);
            if (await MessageDialog.Show(this, "Remove Unused", $"Remove {unused.Count} values no game uses? {names}", "Remove", "Cancel") == 0)
            {
                field.Remove(unused);
            }
        }

        private void OnClose(object sender, RoutedEventArgs e) => Close();
    }
}
