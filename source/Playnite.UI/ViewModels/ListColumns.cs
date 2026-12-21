using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Playnite.UI.ViewModels
{
    /// <summary>One column the list view can show.</summary>
    public sealed record ListColumn(GameField Field, string Header, LibrarySort Sort, double DefaultWidth)
    {
        public bool IsIcon => Field == GameField.Icon;
    }

    /// <summary>
    /// The list view's columns: which are shown, in what order and how wide. Stored in upstream's
    /// settings (ViewSettings.ListViewColumns and ListViewColumsOrder), so a config.json from
    /// Windows Playnite keeps its columns.
    /// </summary>
    public sealed class ListColumns
    {
        public const double MinWidth = 25; // upstream's limit, so a column can't be dragged out of sight

        /// <summary>Every column, in the order of upstream's column menu.</summary>
        public static IReadOnlyList<ListColumn> All { get; } = new List<ListColumn>
        {
            new(GameField.Icon, "Icon", LibrarySort.Name, 32),
            new(GameField.Name, "Name", LibrarySort.Name, 300),
            new(GameField.Platforms, "Platform", LibrarySort.Platform, 140),
            new(GameField.PluginId, "Library", LibrarySort.Library, 110),
            new(GameField.Developers, "Developer", LibrarySort.Developer, 160),
            new(GameField.Publishers, "Publisher", LibrarySort.Publisher, 160),
            new(GameField.ReleaseDate, "Release Date", LibrarySort.ReleaseDate, 110),
            new(GameField.Genres, "Genre", LibrarySort.Genre, 180),
            new(GameField.Categories, "Category", LibrarySort.Category, 140),
            new(GameField.Features, "Features", LibrarySort.Features, 180),
            new(GameField.Tags, "Tag", LibrarySort.Tag, 140),
            new(GameField.IsInstalled, "Installed", LibrarySort.Installed, 100),
            new(GameField.InstallDirectory, "Installation Folder", LibrarySort.InstallFolder, 240),
            new(GameField.InstallSize, "Install Size", LibrarySort.InstallSize, 100),
            new(GameField.Roms, "Image, ROM or ISO Path", LibrarySort.RomPath, 240),
            new(GameField.LastActivity, "Last Played", LibrarySort.LastPlayed, 110),
            new(GameField.RecentActivity, "Recent Activity", LibrarySort.RecentActivity, 120),
            new(GameField.Playtime, "Time Played", LibrarySort.Playtime, 110),
            new(GameField.PlayCount, "Play Count", LibrarySort.PlayCount, 90),
            new(GameField.CompletionStatus, "Completion Status", LibrarySort.CompletionStatus, 140),
            new(GameField.Series, "Series", LibrarySort.Series, 140),
            new(GameField.Version, "Version", LibrarySort.Version, 90),
            new(GameField.AgeRatings, "Age Rating", LibrarySort.AgeRating, 110),
            new(GameField.Regions, "Region", LibrarySort.Region, 110),
            new(GameField.Source, "Source", LibrarySort.Source, 110),
            new(GameField.Added, "Added", LibrarySort.RecentlyAdded, 110),
            new(GameField.Modified, "Modified", LibrarySort.Modified, 110),
            new(GameField.UserScore, "User Score", LibrarySort.UserScore, 90),
            new(GameField.CriticScore, "Critic Score", LibrarySort.CriticScore, 90),
            new(GameField.CommunityScore, "Community Score", LibrarySort.CommunityScore, 110),
        };

        private static readonly GameField[] defaultOrder =
        {
            GameField.Icon, GameField.Name, GameField.ReleaseDate, GameField.Genres,
            GameField.LastActivity, GameField.Playtime, GameField.PluginId
        };

        // ListViewColumnsProperties has one property per column; find them by the field each one holds.
        private static readonly Dictionary<GameField, PropertyInfo> properties =
            typeof(ListViewColumnsProperties).GetProperties()
                .Where(a => a.PropertyType == typeof(ListViewColumnProperty) && a.CanRead && a.CanWrite)
                .Select(a => (prop: a, field: (a.GetValue(new ListViewColumnsProperties()) as ListViewColumnProperty)?.Field))
                .Where(a => a.field != null)
                .GroupBy(a => a.field.Value)
                .ToDictionary(a => a.Key, a => a.First().prop);

        private readonly ViewSettings view;

        /// <summary>Visibility, order or width changed.</summary>
        public event Action Changed;

        /// <param name="view">Settings to keep the columns in; null for defaults that aren't saved.</param>
        public ListColumns(ViewSettings view = null)
        {
            this.view = view ?? new ViewSettings();
            if (this.view.ListViewColumns == null)
            {
                var columns = new ListViewColumnsProperties();
                foreach (var field in defaultOrder)
                {
                    Property(columns, field).Visible = true;
                }

                this.view.ListViewColumns = columns;
            }

            if (this.view.ListViewColumsOrder == null || this.view.ListViewColumsOrder.Count == 0)
            {
                this.view.ListViewColumsOrder = defaultOrder.ToList();
            }

            Rebuild();
        }

        /// <summary>The columns shown, left to right.</summary>
        public IReadOnlyList<ListColumn> Visible { get; private set; } = Array.Empty<ListColumn>();

        public double TotalWidth => Visible.Sum(WidthOf);

        public bool IsVisible(ListColumn column) => Property(column.Field)?.Visible == true;

        public double WidthOf(ListColumn column)
        {
            var width = Property(column.Field)?.Width ?? double.NaN;
            return double.IsNaN(width) || width <= 0 ? column.DefaultWidth : Math.Max(MinWidth, width);
        }

        public void SetWidth(ListColumn column, double width)
        {
            if (Property(column.Field) is { } property)
            {
                property.Width = Math.Max(MinWidth, Math.Round(width));
                Changed?.Invoke();
            }
        }

        /// <summary>Shows or hides a column; one column always stays.</summary>
        public void SetVisible(ListColumn column, bool visible)
        {
            if (Property(column.Field) is not { } property || property.Visible == visible || (!visible && Visible.Count <= 1))
            {
                return;
            }

            property.Visible = visible;
            if (visible && !view.ListViewColumsOrder.Contains(column.Field))
            {
                view.ListViewColumsOrder.Add(column.Field);
            }

            Rebuild();
            Changed?.Invoke();
        }

        /// <summary>Moves a column to another position among the visible ones (drag and drop of a header).</summary>
        public void Move(ListColumn column, int visibleIndex)
        {
            var order = Visible.ToList();
            if (!order.Remove(column))
            {
                return;
            }

            order.Insert(Math.Clamp(visibleIndex, 0, order.Count), column);
            // Hidden columns keep their place after the visible ones.
            view.ListViewColumsOrder = order.Select(a => a.Field)
                .Concat(view.ListViewColumsOrder.Where(a => order.All(b => b.Field != a)))
                .ToList();
            Rebuild();
            Changed?.Invoke();
        }

        private void Rebuild()
        {
            var order = view.ListViewColumsOrder;
            Visible = All.Where(IsVisible)
                .OrderBy(a => order.IndexOf(a.Field) is var index && index >= 0 ? index : int.MaxValue)
                .ToList();
        }

        private ListViewColumnProperty Property(GameField field) => Property(view.ListViewColumns, field);

        private static ListViewColumnProperty Property(ListViewColumnsProperties columns, GameField field)
        {
            if (columns == null || !properties.TryGetValue(field, out var property))
            {
                return null;
            }

            if (property.GetValue(columns) is not ListViewColumnProperty value)
            {
                value = new ListViewColumnProperty(field);
                property.SetValue(columns, value);
            }

            return value;
        }
    }
}
