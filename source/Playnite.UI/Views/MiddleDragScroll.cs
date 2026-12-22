using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System;
using System.Diagnostics;
using System.Linq;

namespace Playnite.UI.Views
{
    /// <summary>
    /// Middle-button autoscroll, as in browsers on Windows: hold the middle button and move the pointer away from
    /// where you pressed; the list keeps scrolling that way, faster the further away the pointer is, until the button
    /// is released. The press doesn't select anything.
    /// </summary>
    public sealed class MiddleDragScroll
    {
        /// <summary>Pointer distance (px) that doesn't scroll yet, so a press without moving does nothing.</summary>
        public const double DeadZone = 10;

        private readonly Control target;
        private readonly DispatcherTimer timer;
        private readonly Stopwatch clock = new Stopwatch();
        private ScrollViewer scroller;
        private Point origin;
        private Point current;
        private TimeSpan lastTick;
        private bool scrolling;

        private MiddleDragScroll(Control target)
        {
            this.target = target;
            timer = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Render, (_, _) => Tick());
            target.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
            target.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
            target.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel);
            target.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => Stop(), RoutingStrategies.Tunnel | RoutingStrategies.Direct);
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, MiddleDragScroll> attached = new();

        public static MiddleDragScroll Attach(Control target)
        {
            var scroll = new MiddleDragScroll(target);
            attached.AddOrUpdate(target, scroll);
            return scroll;
        }

        /// <summary>The autoscroll attached to a control (tests step it without the timer).</summary>
        public static MiddleDragScroll For(Control target) => attached.TryGetValue(target, out var scroll) ? scroll : null;

        public bool IsScrolling => scrolling;

        /// <summary>Scroll speed in px per second for a pointer this far (px) from where the button was pressed.</summary>
        public static double Speed(double distance)
        {
            var beyond = Math.Abs(distance) - DeadZone;
            if (beyond <= 0)
            {
                return 0;
            }

            // Gentle near the press point, quick further out: 50 px ≈ 400 px/s, 150 px ≈ 1900 px/s.
            return Math.Sign(distance) * (6 * beyond + 0.06 * beyond * beyond);
        }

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

            scrolling = true;
            origin = current = e.GetPosition(target);
            e.Pointer.Capture(target);
            target.Cursor = new Cursor(StandardCursorType.SizeNorthSouth);
            clock.Restart();
            lastTick = TimeSpan.Zero;
            timer.Start();
            e.Handled = true;
        }

        private void OnMoved(object sender, PointerEventArgs e)
        {
            if (scrolling)
            {
                current = e.GetPosition(target);
                e.Handled = true;
            }
        }

        private void OnReleased(object sender, PointerReleasedEventArgs e)
        {
            if (!scrolling || e.InitialPressMouseButton != MouseButton.Middle)
            {
                return;
            }

            e.Pointer.Capture(null);
            Stop();
            e.Handled = true;
        }

        /// <summary>Scrolls by speed × time since the last tick, so the speed doesn't depend on the timer's rate.</summary>
        private void Tick()
        {
            if (!scrolling || scroller == null)
            {
                return;
            }

            var now = clock.Elapsed;
            var seconds = (now - lastTick).TotalSeconds;
            lastTick = now;
            Advance(seconds);
        }

        /// <summary>Moves the list as <paramref name="seconds"/> of scrolling at the current pointer distance would.</summary>
        public void Advance(double seconds)
        {
            if (!scrolling || scroller == null)
            {
                return;
            }

            var delta = current - origin;
            var maxX = Math.Max(0, scroller.Extent.Width - scroller.Viewport.Width);
            var maxY = Math.Max(0, scroller.Extent.Height - scroller.Viewport.Height);
            var x = maxX > 0 ? scroller.Offset.X + Speed(delta.X) * seconds : scroller.Offset.X;
            var y = scroller.Offset.Y + Speed(delta.Y) * seconds;
            scroller.Offset = new Vector(Math.Clamp(x, 0, maxX), Math.Clamp(y, 0, maxY));
        }

        private void Stop()
        {
            if (!scrolling)
            {
                return;
            }

            scrolling = false;
            timer.Stop();
            clock.Stop();
            target.Cursor = null;
        }
    }
}
