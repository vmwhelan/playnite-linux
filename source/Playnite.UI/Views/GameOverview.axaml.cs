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
                UpdateLayoutForWidth();
            };
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == CompactProperty || change.Property == BoundsProperty)
            {
                UpdateLayoutForWidth();
            }
        }

        /// <summary>
        /// Like upstream's overview, everything follows the width: the background keeps its shape
        /// (so it grows and shrinks with the panel), the cover scales with it, the title wraps
        /// beside the cover, and a narrow panel puts the description under the details.
        /// </summary>
        private void UpdateLayoutForWidth()
        {
            var width = Bounds.Width;
            if (width <= 0)
            {
                return;
            }

            var compact = Compact;
            BannerImage.IsVisible = !compact && (Game?.ShowBackground ?? true);
            BannerShade.IsVisible = !compact;
            CoverBox.IsVisible = !compact && (Game?.ShowCover ?? true);
            var side = compact ? 14 : Math.Clamp(width * 0.035, 16, 40);
            // The image never sets the banner's height: a tall picture (or a portrait cover used
            // as the background) is cropped instead of pushing the details down.
            var bannerHeight = compact ? 0 : Math.Clamp(width * 0.42, 200, 560);
            Banner.MinHeight = bannerHeight;
            BannerImage.Height = bannerHeight;
            BannerShade.Height = bannerHeight;
            Header.Margin = compact ? new Thickness(side, 16, side, 0) : new Thickness(side, 90, side, 0);
            Body.Margin = new Thickness(side, compact ? 16 : 18, side, 24);
            TitleText.FontSize = compact ? 22 : Math.Clamp(width * 0.024, 22, 30);
            var coverHeight = Math.Clamp(width * 0.13, 110, 200);
            CoverBox.Height = coverHeight;
            CoverBox.Width = Math.Round(coverHeight * 0.75);

            var oneColumn = compact || width < 720;
            InfoGrid.ColumnDefinitions = new ColumnDefinitions(oneColumn ? "*" : "300,*");
            Grid.SetColumn(DescriptionPanel, oneColumn ? 0 : 1);
            Grid.SetRow(DescriptionPanel, oneColumn ? 1 : 0);
            InfoGrid.RowDefinitions = new RowDefinitions(oneColumn ? "Auto,Auto" : "Auto");
            InfoGrid.RowSpacing = oneColumn ? 18 : 0;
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
