using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Playnite.UI.ViewModels;
using System;
using System.ComponentModel;
using System.Linq;

namespace Playnite.UI.Views
{
    /// <summary>
    /// Lays its children out side by side, one per visible list column, each as wide as its
    /// column and clipped to it, so long text never runs into the next column.
    /// </summary>
    public abstract class ColumnsPanel : Panel
    {
        public static readonly StyledProperty<ListColumns> ColumnsProperty =
            AvaloniaProperty.Register<ColumnsPanel, ListColumns>(nameof(Columns));

        public const double CellPadding = 6;

        public ListColumns Columns
        {
            get => GetValue(ColumnsProperty);
            set => SetValue(ColumnsProperty, value);
        }

        private ListColumns subscribed;
        private string builtFor;

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == ColumnsProperty && this.IsAttachedToVisualTree())
            {
                Subscribe(Columns);
                RebuildIfNeeded(force: true);
            }
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            Subscribe(Columns);
            RebuildIfNeeded(force: false);
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            Subscribe(null);
        }

        private void Subscribe(ListColumns columns)
        {
            if (subscribed != null)
            {
                subscribed.Changed -= OnColumnsChanged;
            }

            subscribed = columns;
            if (subscribed != null)
            {
                subscribed.Changed += OnColumnsChanged;
            }
        }

        private void OnColumnsChanged()
        {
            RebuildIfNeeded(force: false);
            InvalidateMeasure();
        }

        /// <summary>Rebuilds the cells when the visible columns or their order changed.</summary>
        protected void RebuildIfNeeded(bool force)
        {
            var key = Columns == null ? string.Empty : string.Join(",", Columns.Visible.Select(a => (int)a.Field));
            if (!force && key == builtFor)
            {
                return;
            }

            builtFor = key;
            Children.Clear();
            if (Columns != null)
            {
                foreach (var column in Columns.Visible)
                {
                    Children.Add(CreateCell(column));
                }
            }

            OnCellsCreated();
        }

        protected abstract Control CreateCell(ListColumn column);

        protected virtual void OnCellsCreated()
        {
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var columns = Columns?.Visible;
            double width = 0, height = 0;
            for (var i = 0; i < Children.Count; i++)
            {
                var columnWidth = columns != null && i < columns.Count ? Columns.WidthOf(columns[i]) : 0;
                Children[i].Measure(new Size(columnWidth, availableSize.Height));
                width += columnWidth;
                height = Math.Max(height, Children[i].DesiredSize.Height);
            }

            return new Size(width, height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var columns = Columns?.Visible;
            double x = 0;
            for (var i = 0; i < Children.Count; i++)
            {
                var columnWidth = columns != null && i < columns.Count ? Columns.WidthOf(columns[i]) : 0;
                Children[i].Arrange(new Rect(x, 0, columnWidth, finalSize.Height));
                x += columnWidth;
            }

            return finalSize;
        }
    }

    /// <summary>One game in the list view: a cell per visible column.</summary>
    public sealed class GameRow : ColumnsPanel
    {
        private GameViewModel game;

        public GameRow()
        {
            Background = Brushes.Transparent;
            DataContextChanged += (_, _) => Bind(DataContext as GameViewModel);
        }

        private void Bind(GameViewModel value)
        {
            if (game != null)
            {
                game.PropertyChanged -= OnGameChanged;
            }

            game = value;
            if (game != null && this.IsAttachedToVisualTree())
            {
                game.PropertyChanged += OnGameChanged;
            }

            Classes.Set("notinstalled", game != null && !game.IsInstalled);
            Refresh();
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            if (game != null)
            {
                game.PropertyChanged -= OnGameChanged;
                game.PropertyChanged += OnGameChanged;
            }
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            if (game != null)
            {
                game.PropertyChanged -= OnGameChanged;
            }
        }

        private void OnGameChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is null or "" or nameof(GameViewModel.Icon) or nameof(GameViewModel.IsInstalled) or nameof(GameViewModel.IsRunning))
            {
                Classes.Set("notinstalled", game != null && !game.IsInstalled);
                Refresh();
            }
        }

        protected override void OnCellsCreated() => Refresh();

        private void Refresh()
        {
            var columns = Columns?.Visible;
            if (columns == null || game == null)
            {
                return;
            }

            for (var i = 0; i < Children.Count && i < columns.Count; i++)
            {
                var column = columns[i];
                if (Children[i] is Image image)
                {
                    image.Source = game.Icon;
                }
                else if (Children[i] is TextBlock text)
                {
                    var isName = column.Field == Playnite.SDK.Models.GameField.Name;
                    text.Text = (isName && game.IsRunning ? "▶ " : string.Empty) + game.FieldText(column.Sort);
                    if (!isName && Application.Current?.TryFindResource("PnTextDim", out var dim) == true && dim is IBrush brush)
                    {
                        text.Foreground = brush;
                    }
                }
            }
        }

        protected override Control CreateCell(ListColumn column)
        {
            if (column.IsIcon)
            {
                var image = new Image
                {
                    Width = 20,
                    Height = 20,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                RenderOptions.SetBitmapInterpolationMode(image, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
                return image;
            }

            return new TextBlock
            {
                Padding = new Thickness(CellPadding, 0),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                ClipToBounds = true
            };
        }
    }

    /// <summary>
    /// The list view's column headers, as upstream: click to sort (again to reverse), drag an edge
    /// to resize, drag a header to move it, right-click to choose columns.
    /// </summary>
    public sealed class GameTableHeader : ColumnsPanel
    {
        public static readonly StyledProperty<LibraryViewModel> LibraryProperty =
            AvaloniaProperty.Register<GameTableHeader, LibraryViewModel>(nameof(Library));

        public LibraryViewModel Library
        {
            get => GetValue(LibraryProperty);
            set => SetValue(LibraryProperty, value);
        }

        private const double ResizeGrip = 6;
        private ListColumn resizing;
        private double resizeStartX, resizeStartWidth;
        private ListColumn dragging;
        private Point dragStart;
        private bool dragMoved;

        public GameTableHeader()
        {
            Background = Brushes.Transparent;
            Height = 30;
            ContextRequested += OnContextRequested;
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == LibraryProperty)
            {
                if (change.OldValue is LibraryViewModel old)
                {
                    old.PropertyChanged -= OnLibraryChanged;
                }

                if (change.NewValue is LibraryViewModel value)
                {
                    value.PropertyChanged += OnLibraryChanged;
                }

                UpdateSortMarks();
            }
        }

        private void OnLibraryChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(LibraryViewModel.Sort) or nameof(LibraryViewModel.SortDescending))
            {
                UpdateSortMarks();
            }
        }

        protected override void OnCellsCreated() => UpdateSortMarks();

        protected override Control CreateCell(ListColumn column)
        {
            var text = new TextBlock
            {
                Text = column.IsIcon ? string.Empty : column.Header,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(CellPadding, 0, 2, 0)
            };
            var mark = new TextBlock { FontSize = 9, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
            var content = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(mark, Dock.Right);
            content.Children.Add(mark);
            content.Children.Add(text);
            return new Border
            {
                Tag = column,
                Classes = { "colheader" },
                ClipToBounds = true,
                Child = content,
                Margin = new Thickness(0, 0, 1, 0)
            };
        }

        private void UpdateSortMarks()
        {
            var library = Library;
            foreach (var cell in Children.OfType<Border>())
            {
                if (cell.Tag is ListColumn column && cell.Child is DockPanel panel && panel.Children[0] is TextBlock mark)
                {
                    var sorted = library != null && !column.IsIcon && library.Sort == column.Sort;
                    mark.Text = sorted ? (library.SortDescending ? "▼" : "▲") : string.Empty;
                }
            }
        }

        private (ListColumn column, double left) ColumnAt(double x)
        {
            double left = 0;
            foreach (var column in Columns?.Visible ?? Array.Empty<ListColumn>())
            {
                var width = Columns.WidthOf(column);
                if (x < left + width)
                {
                    return (column, left);
                }

                left += width;
            }

            return (null, left);
        }

        /// <summary>The column whose right edge is under x, for resizing.</summary>
        private ListColumn EdgeAt(double x)
        {
            double right = 0;
            foreach (var column in Columns?.Visible ?? Array.Empty<ListColumn>())
            {
                right += Columns.WidthOf(column);
                if (Math.Abs(x - right) <= ResizeGrip)
                {
                    return column;
                }
            }

            return null;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            var x = e.GetPosition(this).X;
            if (resizing != null)
            {
                Columns.SetWidth(resizing, resizeStartWidth + x - resizeStartX);
                return;
            }

            if (dragging != null)
            {
                dragMoved |= Math.Abs(x - dragStart.X) > 8;
                Cursor = dragMoved ? new Cursor(StandardCursorType.DragMove) : null;
                return;
            }

            Cursor = EdgeAt(x) != null ? new Cursor(StandardCursorType.SizeWestEast) : null;
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            var point = e.GetCurrentPoint(this);
            if (!point.Properties.IsLeftButtonPressed || Columns == null)
            {
                return;
            }

            var x = point.Position.X;
            if (EdgeAt(x) is { } edge)
            {
                resizing = edge;
                resizeStartX = x;
                resizeStartWidth = Columns.WidthOf(edge);
            }
            else
            {
                dragging = ColumnAt(x).column;
                dragStart = point.Position;
                dragMoved = false;
            }

            e.Pointer.Capture(this);
            e.Handled = true;
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            var x = e.GetPosition(this).X;
            if (dragging != null && Columns != null)
            {
                if (dragMoved)
                {
                    // Drop before the column under the pointer, or after it past its middle.
                    var (target, left) = ColumnAt(x);
                    var index = target == null ? Columns.Visible.Count
                        : Columns.Visible.ToList().IndexOf(target) + (x > left + Columns.WidthOf(target) / 2 ? 1 : 0);
                    if (index > Columns.Visible.ToList().IndexOf(dragging))
                    {
                        index--;
                    }

                    Columns.Move(dragging, index);
                }
                else
                {
                    SortBy(dragging);
                }
            }

            resizing = null;
            dragging = null;
            Cursor = null;
            e.Pointer.Capture(null);
        }

        private void SortBy(ListColumn column)
        {
            if (Library == null || column.IsIcon)
            {
                return;
            }

            if (Library.Sort == column.Sort)
            {
                Library.SortDescending = !Library.SortDescending;
            }
            else
            {
                Library.Sort = column.Sort;
            }
        }

        private void OnContextRequested(object sender, ContextRequestedEventArgs e)
        {
            ShowColumnMenu(this);
            e.Handled = true;
        }

        /// <summary>The column chooser; the window also opens it from the empty part of the header strip.</summary>
        public void ShowColumnMenu(Control target)
        {
            if (Columns == null)
            {
                return;
            }

            var menu = new ContextMenu();
            foreach (var column in ListColumns.All)
            {
                var item = new MenuItem
                {
                    Header = column.Header,
                    ToggleType = MenuItemToggleType.CheckBox,
                    IsChecked = Columns.IsVisible(column),
                    StaysOpenOnClick = true
                };
                item.Click += (_, _) =>
                {
                    Columns.SetVisible(column, !Columns.IsVisible(column));
                    item.IsChecked = Columns.IsVisible(column);
                };
                menu.Items.Add(item);
            }

            menu.Open(target);
        }
    }
}
