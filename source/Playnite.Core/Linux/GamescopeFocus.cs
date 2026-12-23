using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace Playnite.Linux
{
    /// <summary>
    /// Decides what's on screen in Playnite's gamescope session. Gamescope runs in Steam mode (-e), where it shows
    /// only windows tagged with an app id (STEAM_GAME) and puts the app ids listed on its root window
    /// (GAMESCOPECTRL_BASELAYER_APPID) in front in that order. This tags every window as Playnite's or a game's as
    /// it appears, and puts games in front while one runs, Playnite otherwise (or when asked, e.g. the Guide button).
    /// </summary>
    public sealed class GamescopeFocus : IDisposable
    {
        /// <summary>Playnite's windows ("PN").</summary>
        public const uint PlayniteAppId = 0x504E;

        /// <summary>Every other window: what games (and their launchers) open.</summary>
        public const uint GameAppId = 0x504F;

        private static readonly ILogger logger = LogManager.GetLogger();
        private readonly string displayName;
        private readonly int ownPid;
        private readonly Thread thread;
        private readonly ManualResetEventSlim ready = new();
        private volatile bool stopping;
        private volatile bool gameInFront;
        private volatile bool frontChanged = true;
        private string startError;

        /// <summary>Raised (on its own thread) when a window is tagged: (window, app id).</summary>
        public event Action<ulong, uint> WindowTagged;

        private GamescopeFocus(string displayName, int ownPid)
        {
            this.displayName = displayName;
            this.ownPid = ownPid;
            thread = new Thread(Run) { IsBackground = true, Name = "Gamescope focus" };
        }

        /// <summary>Starts controlling gamescope's X display; null when it can't (the reason is logged).</summary>
        /// <param name="displayName">The X display (null: $DISPLAY).</param>
        /// <param name="ownPid">Windows of this process are Playnite's (default: this process).</param>
        public static GamescopeFocus Start(string displayName = null, int? ownPid = null)
        {
            var focus = new GamescopeFocus(displayName, ownPid ?? Environment.ProcessId);
            focus.thread.Start();
            focus.ready.Wait(TimeSpan.FromSeconds(5));
            if (focus.startError != null)
            {
                logger.Warn($"Can't control gamescope's focus: {focus.startError}");
                focus.Dispose();
                return null;
            }

            logger.Info("Controlling gamescope's focus.");
            return focus;
        }

        /// <summary>A game in front (true) or Playnite (false).</summary>
        public bool GameInFront
        {
            get => gameInFront;
            set
            {
                if (gameInFront != value)
                {
                    gameInFront = value;
                    frontChanged = true;
                }
            }
        }

        private void Run()
        {
            var display = X.XOpenDisplay(displayName);
            if (display == IntPtr.Zero)
            {
                startError = $"X display {displayName ?? Environment.GetEnvironmentVariable("DISPLAY")} can't be opened.";
                ready.Set();
                return;
            }

            try
            {
                var root = X.XDefaultRootWindow(display);
                var atoms = new Atoms(display);
                X.XSelectInput(display, root, X.SubstructureNotifyMask);
                foreach (var window in X.Children(display, root))
                {
                    if (X.IsViewable(display, window))
                    {
                        Tag(display, atoms, window);
                    }
                }

                X.XFlush(display);
                ready.Set();
                var ev = new X.XEvent();
                while (!stopping)
                {
                    while (X.XPending(display) > 0)
                    {
                        X.XNextEvent(display, ref ev);
                        if (ev.type == X.MapNotify)
                        {
                            Tag(display, atoms, ev.map.window);
                        }
                    }

                    if (frontChanged)
                    {
                        frontChanged = false;
                        var order = gameInFront ? new[] { GameAppId, PlayniteAppId } : new[] { PlayniteAppId, GameAppId };
                        X.SetCardinals(display, root, atoms.BaseLayer, order);
                    }

                    X.XFlush(display);
                    Thread.Sleep(15);
                }
            }
            catch (Exception e)
            {
                startError ??= e.Message;
                logger.Error(e, "Gamescope focus control stopped");
                ready.Set();
            }
            finally
            {
                X.XCloseDisplay(display);
            }
        }

        private void Tag(IntPtr display, Atoms atoms, ulong window)
        {
            if (X.GetCardinal(display, window, atoms.SteamGame) != null)
            {
                return; // tagged already (by us, or by Steam for its own games)
            }

            var pid = X.GetCardinal(display, window, atoms.WmPid);
            var appId = pid == (uint)ownPid ? PlayniteAppId : GameAppId;
            X.SetCardinals(display, window, atoms.SteamGame, new[] { appId });
            WindowTagged?.Invoke(window, appId);
        }

        public void Dispose()
        {
            stopping = true;
            if (thread.IsAlive && Thread.CurrentThread != thread)
            {
                thread.Join(TimeSpan.FromSeconds(2));
            }

            ready.Dispose();
        }

        private sealed class Atoms
        {
            public readonly ulong SteamGame;
            public readonly ulong BaseLayer;
            public readonly ulong WmPid;

            public Atoms(IntPtr display)
            {
                SteamGame = X.XInternAtom(display, "STEAM_GAME", false);
                BaseLayer = X.XInternAtom(display, "GAMESCOPECTRL_BASELAYER_APPID", false);
                WmPid = X.XInternAtom(display, "_NET_WM_PID", false);
            }
        }
    }

    /// <summary>The bits of Xlib the gamescope integration uses (and its tests).</summary>
    internal static class X
    {
        private const string Lib = "libX11.so.6";
        public const long SubstructureNotifyMask = 1L << 19;
        public const int MapNotify = 19;
        private const ulong XA_CARDINAL = 6;
        private const int PropModeReplace = 0;
        private const int IsViewableState = 2;

        [StructLayout(LayoutKind.Sequential)]
        public struct XMapEvent
        {
            public int type;
            public ulong serial;
            public int send_event;
            public IntPtr display;
            public ulong @event;
            public ulong window;
            public int override_redirect;
        }

        /// <summary>XEvent is a union of 24 longs; only the map event is read.</summary>
        [StructLayout(LayoutKind.Explicit, Size = 24 * 8)]
        public struct XEvent
        {
            [FieldOffset(0)] public int type;
            [FieldOffset(0)] public XMapEvent map;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct XWindowAttributes
        {
            public int x, y, width, height, border_width, depth;
            public IntPtr visual;
            public ulong root;
            public int @class, bit_gravity, win_gravity, backing_store;
            public ulong backing_planes, backing_pixel;
            public int save_under;
            public ulong colormap;
            public int map_installed, map_state;
            public long all_event_masks, your_event_mask, do_not_propagate_mask;
            public int override_redirect;
            public IntPtr screen;
        }

        [DllImport(Lib)] public static extern IntPtr XOpenDisplay(string name);
        [DllImport(Lib)] public static extern int XCloseDisplay(IntPtr display);
        [DllImport(Lib)] public static extern ulong XDefaultRootWindow(IntPtr display);
        [DllImport(Lib)] public static extern ulong XInternAtom(IntPtr display, string name, bool onlyIfExists);
        [DllImport(Lib)] public static extern int XSelectInput(IntPtr display, ulong window, long mask);
        [DllImport(Lib)] public static extern int XPending(IntPtr display);
        [DllImport(Lib)] public static extern int XNextEvent(IntPtr display, ref XEvent ev);
        [DllImport(Lib)] public static extern int XFlush(IntPtr display);
        [DllImport(Lib)] public static extern int XSync(IntPtr display, bool discard);
        [DllImport(Lib)] public static extern int XFree(IntPtr data);
        [DllImport(Lib)] private static extern int XQueryTree(IntPtr display, ulong window, out ulong root, out ulong parent, out IntPtr children, out uint count);
        [DllImport(Lib)] private static extern int XGetWindowAttributes(IntPtr display, ulong window, out XWindowAttributes attributes);
        [DllImport(Lib)] private static extern int XGetWindowProperty(IntPtr display, ulong window, ulong property, long offset, long length, bool delete,
            ulong reqType, out ulong actualType, out int actualFormat, out ulong count, out ulong bytesAfter, out IntPtr data);
        [DllImport(Lib)] private static extern int XChangeProperty(IntPtr display, ulong window, ulong property, ulong type, int format, int mode, ulong[] data, int count);
        [DllImport(Lib)] public static extern ulong XCreateSimpleWindow(IntPtr display, ulong parent, int x, int y, uint width, uint height, uint borderWidth, ulong border, ulong background);
        [DllImport(Lib)] public static extern int XMapWindow(IntPtr display, ulong window);
        [DllImport(Lib)] public static extern int XDestroyWindow(IntPtr display, ulong window);
        [DllImport(Lib)] private static extern IntPtr XSetErrorHandler(IntPtr handler);

        private delegate int ErrorHandler(IntPtr display, IntPtr error);
        private static readonly ErrorHandler ignoreErrors = (_, _) => 0;

        static X()
        {
            // A window can go away between noticing and tagging it; Xlib's default handler would end the process.
            XSetErrorHandler(Marshal.GetFunctionPointerForDelegate(ignoreErrors));
        }

        public static List<ulong> Children(IntPtr display, ulong window)
        {
            var result = new List<ulong>();
            if (XQueryTree(display, window, out _, out _, out var children, out var count) != 0 && children != IntPtr.Zero)
            {
                for (var i = 0; i < count; i++)
                {
                    result.Add((ulong)Marshal.ReadInt64(children, i * 8));
                }

                XFree(children);
            }

            return result;
        }

        public static bool IsViewable(IntPtr display, ulong window) =>
            XGetWindowAttributes(display, window, out var attributes) != 0 && attributes.map_state == IsViewableState;

        /// <summary>A window's first CARDINAL value of a property, or null when it has none.</summary>
        public static uint? GetCardinal(IntPtr display, ulong window, ulong property)
        {
            if (XGetWindowProperty(display, window, property, 0, 1, false, XA_CARDINAL, out _, out var format, out var count, out _, out var data) != 0)
            {
                return null;
            }

            try
            {
                // 32-bit properties come back as longs.
                return format == 32 && count > 0 && data != IntPtr.Zero ? (uint)Marshal.ReadInt64(data) : null;
            }
            finally
            {
                if (data != IntPtr.Zero)
                {
                    XFree(data);
                }
            }
        }

        /// <summary>Reads all CARDINAL values of a property.</summary>
        public static uint[] GetCardinals(IntPtr display, ulong window, ulong property)
        {
            if (XGetWindowProperty(display, window, property, 0, 1024, false, XA_CARDINAL, out _, out var format, out var count, out _, out var data) != 0)
            {
                return Array.Empty<uint>();
            }

            try
            {
                var values = new uint[format == 32 && data != IntPtr.Zero ? (int)count : 0];
                for (var i = 0; i < values.Length; i++)
                {
                    values[i] = (uint)Marshal.ReadInt64(data, i * 8);
                }

                return values;
            }
            finally
            {
                if (data != IntPtr.Zero)
                {
                    XFree(data);
                }
            }
        }

        public static void SetCardinals(IntPtr display, ulong window, ulong property, uint[] values)
        {
            var data = Array.ConvertAll(values, a => (ulong)a);
            XChangeProperty(display, window, property, XA_CARDINAL, 32, PropModeReplace, data, data.Length);
        }
    }
}
