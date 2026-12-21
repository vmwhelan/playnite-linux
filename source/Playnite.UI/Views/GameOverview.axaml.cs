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
            DataContextChanged += (_, _) => (DataContext as GameViewModel)?.EnsureCover();
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == CompactProperty)
            {
                var compact = Compact;
                CoverBox.Width = compact ? 130 : 180;
                CoverBox.Height = compact ? 182 : 252;
                // One column: description below the details.
                InfoGrid.ColumnDefinitions = new ColumnDefinitions(compact ? "*" : "*,*");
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

        private void OnLink(object sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is Link link && !link.Url.IsNullOrWhiteSpace())
            {
                ProcessStarter.StartUrl(link.Url);
            }
        }
    }
}
