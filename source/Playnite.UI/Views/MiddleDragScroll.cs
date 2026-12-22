using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using System.Linq;

namespace Playnite.UI.Views
{
    /// <summary>
    /// Hold the middle mouse button and drag to scroll a list: the content follows the pointer, like grabbing it.
    /// The press doesn't select anything.
    /// </summary>
    public sealed class MiddleDragScroll
    {
        private readonly Control target;
        private ScrollViewer scroller;
        private Point start;
        private Vector startOffset;
        private bool dragging;

        private MiddleDragScroll(Control target)
        {
            this.target = target;
            target.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
            target.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
            target.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel);
            target.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => Stop(), RoutingStrategies.Tunnel | RoutingStrategies.Direct);
        }

        public static MiddleDragScroll Attach(Control target) => new MiddleDragScroll(target);

        public bool IsDragging => dragging;

        private void OnPressed(object sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(target).Properties.IsMiddleButtonPressed)
            {
                return;
            }

            scroller = target as ScrollViewer ?? target.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
            if (scroller == null)
            {
                return;
            }

            dragging = true;
            start = e.GetPosition(target);
            startOffset = scroller.Offset;
            e.Pointer.Capture(target);
            target.Cursor = new Cursor(StandardCursorType.SizeAll);
            e.Handled = true;
        }

        private void OnMoved(object sender, PointerEventArgs e)
        {
            if (!dragging || scroller == null)
            {
                return;
            }

            var delta = e.GetPosition(target) - start;
            var max = new Vector(
                System.Math.Max(0, scroller.Extent.Width - scroller.Viewport.Width),
                System.Math.Max(0, scroller.Extent.Height - scroller.Viewport.Height));
            scroller.Offset = new Vector(
                System.Math.Clamp(startOffset.X - delta.X, 0, max.X),
                System.Math.Clamp(startOffset.Y - delta.Y, 0, max.Y));
            e.Handled = true;
        }

        private void OnReleased(object sender, PointerReleasedEventArgs e)
        {
            if (!dragging || e.InitialPressMouseButton != MouseButton.Middle)
            {
                return;
            }

            e.Pointer.Capture(null);
            Stop();
            e.Handled = true;
        }

        private void Stop()
        {
            if (!dragging)
            {
                return;
            }

            dragging = false;
            target.Cursor = null;
        }
    }
}
