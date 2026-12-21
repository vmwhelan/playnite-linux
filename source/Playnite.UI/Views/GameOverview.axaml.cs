using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Playnite.Common;
using Playnite.SDK.Models;
using Playnite.UI.ViewModels;

namespace Playnite.UI.Views
{
    public partial class GameOverview : UserControl
    {
        /// <summary>Narrow layout (grid view side panel): smaller cover, description under details.</summary>
        public static readonly StyledProperty<bool> CompactProperty = AvaloniaProperty.Register<GameOverview, bool>(nameof(Compact));

        public bool Compact
        {
            get => GetValue(CompactProperty);
            set => SetValue(CompactProperty, value);
        }

        public GameOverview()
        {
            InitializeComponent();
            // The details view has no cover tiles to trigger loading.
            DataContextChanged += (_, _) =>
            {
                (DataContext as GameViewModel)?.EnsureCover();
                (DataContext as GameViewModel)?.EnsureBackground();
            };
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == CompactProperty)
            {
                // Grid view side panel (upstream): no banner or cover, title on top, one column.
                var compact = Compact;
                Banner.IsVisible = !compact;
                Body.Margin = compact ? new Thickness(14, 16, 14, 16) : new Thickness(40, -110, 40, 24);
                TitleText.FontSize = compact ? 22 : 28;
                InfoGrid.ColumnDefinitions = new ColumnDefinitions(compact ? "*" : "300,*");
                Grid.SetColumn(DescriptionPanel, compact ? 0 : 1);
                Grid.SetRow(DescriptionPanel, compact ? 1 : 0);
                InfoGrid.RowDefinitions = new RowDefinitions(compact ? "Auto,Auto" : "Auto");
                InfoGrid.RowSpacing = compact ? 18 : 0;
            }
        }

        private GameViewModel Game => DataContext as GameViewModel;

        private void OnMore(object sender, RoutedEventArgs e)
        {
            if (Game != null && TopLevel.GetTopLevel(this) is DesktopWindow window)
            {
                window.ShowGameMenu(Game, MoreButton);
            }
        }

        private void OnValue(object sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is not DetailValue value)
            {
                return;
            }

            if (!value.Url.IsNullOrWhiteSpace())
            {
                ProcessStarter.StartUrl(value.Url);
            }
            else if (!value.Folder.IsNullOrWhiteSpace())
            {
                ProcessStarter.StartUrl(value.Folder);
            }
            else if (value.FilterGroup != null && TopLevel.GetTopLevel(this)?.DataContext is DesktopViewModel desktop)
            {
                desktop.Library.FilterBy(value.FilterGroup, value.FilterId);
            }
        }
    }
}
