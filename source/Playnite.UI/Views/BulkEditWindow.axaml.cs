using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Playnite.UI.ViewModels;
using System.Linq;

namespace Playnite.UI.Views
{
    /// <summary>Upstream's game editor with several games selected. Returns true when saved.</summary>
    public partial class BulkEditWindow : Window
    {
        public BulkEditWindow()
        {
            InitializeComponent();
        }

        private BulkEditViewModel Model => DataContext as BulkEditViewModel;

        private void OnSave(object sender, RoutedEventArgs e)
        {
            if (Model.Save())
            {
                Close(true);
            }
        }

        private void OnCancel(object sender, RoutedEventArgs e) => Close(false);

        private void OnNewValueKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && sender is TextBox box)
            {
                AddValue(box);
                e.Handled = true;
            }
        }

        private void OnAddValue(object sender, RoutedEventArgs e)
        {
            var box = ((sender as Control)?.Parent as Panel)?.Children.OfType<TextBox>().FirstOrDefault();
            if (box != null)
            {
                AddValue(box);
            }
        }

        private static void AddValue(TextBox box)
        {
            if (box.DataContext is BulkPickerField field)
            {
                field.Add(box.Text);
                box.Text = string.Empty;
            }
        }
    }
}
