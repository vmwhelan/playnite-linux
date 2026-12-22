using Avalonia.Controls;
using Avalonia.Interactivity;
using Playnite.UI.ViewModels;
using System;

namespace Playnite.UI.Views
{
    /// <summary>Progress of a backup or restore run at startup; Continue after a failure starts Playnite anyway.</summary>
    public partial class DataActionWindow : Window
    {
        public DataActionWindow()
        {
            InitializeComponent();
        }

        /// <summary>Continue after a failure.</summary>
        public event Action Continued;

        private void OnCancel(object sender, RoutedEventArgs e) => (DataContext as DataActionViewModel)?.Cancel();

        private void OnContinue(object sender, RoutedEventArgs e) => Continued?.Invoke();
    }
}
