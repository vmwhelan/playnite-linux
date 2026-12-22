using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Playnite.UI.Services
{

    /// <summary>WebKitGTK 4.1 / libsoup 3 calls Avalonia's WebView doesn't offer on Linux (cookies, hiding the window). All run on the GTK thread.</summary>
    internal static unsafe class GtkWebKit
    {
        private const string Gtk = "libgtk-3.so.0";
        private const string WebKit = "libwebkit2gtk-4.1.so.0";
        private const string Soup = "libsoup-3.0.so.0";
        private const string GLib = "libglib-2.0.so.0";
        private const string GObject = "libgobject-2.0.so.0";

        [DllImport(GLib)] private static extern uint g_idle_add(delegate* unmanaged<IntPtr, int> function, IntPtr data);
        [DllImport(GLib)] private static extern void g_list_free(IntPtr list);
        [DllImport(GLib)] private static extern void g_free(IntPtr mem);
        [DllImport(GLib)] private static extern IntPtr g_date_time_new_from_unix_utc(long t);
        [DllImport(GLib)] private static extern long g_date_time_to_unix(IntPtr dt);
        [DllImport(GLib)] private static extern void g_date_time_unref(IntPtr dt);
        [DllImport(GObject)] private static extern void g_object_unref(IntPtr obj);
        [DllImport(Gtk)] private static extern void gtk_widget_hide(IntPtr widget);
        [DllImport(Gtk)] private static extern void gtk_widget_show(IntPtr widget);
        [DllImport(Gtk)] private static extern void gtk_window_close(IntPtr window);
        [DllImport(Gtk)] private static extern void gtk_window_present(IntPtr window);
        [DllImport(GObject)] private static extern ulong g_signal_connect_data(IntPtr instance, string signal, delegate* unmanaged<IntPtr, IntPtr, IntPtr, int> handler, IntPtr data, IntPtr destroy, int flags);
        [DllImport(WebKit)] private static extern IntPtr webkit_web_view_get_context(IntPtr view);
        [DllImport(WebKit)] private static extern IntPtr webkit_web_context_get_cookie_manager(IntPtr context);
        [DllImport(WebKit)] private static extern void webkit_cookie_manager_get_all_cookies(IntPtr manager, IntPtr cancellable, delegate* unmanaged<IntPtr, IntPtr, IntPtr, void> callback, IntPtr data);
        [DllImport(WebKit)] private static extern IntPtr webkit_cookie_manager_get_all_cookies_finish(IntPtr manager, IntPtr result, out IntPtr error);
        [DllImport(WebKit)] private static extern void webkit_cookie_manager_add_cookie(IntPtr manager, IntPtr cookie, IntPtr cancellable, delegate* unmanaged<IntPtr, IntPtr, IntPtr, void> callback, IntPtr data);
        [DllImport(WebKit)] private static extern int webkit_cookie_manager_add_cookie_finish(IntPtr manager, IntPtr result, out IntPtr error);
        [DllImport(WebKit)] private static extern void webkit_cookie_manager_delete_cookie(IntPtr manager, IntPtr cookie, IntPtr cancellable, delegate* unmanaged<IntPtr, IntPtr, IntPtr, void> callback, IntPtr data);
        [DllImport(WebKit)] private static extern int webkit_cookie_manager_delete_cookie_finish(IntPtr manager, IntPtr result, out IntPtr error);
        [DllImport(WebKit)] private static extern void webkit_cookie_manager_set_persistent_storage(IntPtr manager, string filename, int storage);
        [DllImport(Soup)] private static extern IntPtr soup_cookie_new(string name, string value, string domain, string path, int maxAge);
        [DllImport(Soup)] private static extern void soup_cookie_free(IntPtr cookie);
        [DllImport(Soup)] private static extern IntPtr soup_cookie_get_name(IntPtr cookie);
        [DllImport(Soup)] private static extern IntPtr soup_cookie_get_value(IntPtr cookie);
        [DllImport(Soup)] private static extern IntPtr soup_cookie_get_domain(IntPtr cookie);
        [DllImport(Soup)] private static extern IntPtr soup_cookie_get_path(IntPtr cookie);
        [DllImport(Soup)] private static extern IntPtr soup_cookie_get_expires(IntPtr cookie);
        [DllImport(Soup)] private static extern int soup_cookie_get_secure(IntPtr cookie);
        [DllImport(Soup)] private static extern int soup_cookie_get_http_only(IntPtr cookie);
        [DllImport(Soup)] private static extern void soup_cookie_set_expires(IntPtr cookie, IntPtr expires);
        [DllImport(Soup)] private static extern void soup_cookie_set_secure(IntPtr cookie, int secure);
        [DllImport(Soup)] private static extern void soup_cookie_set_http_only(IntPtr cookie, int httpOnly);

        public sealed record Cookie(string Name, string Value, string Domain, string Path, DateTime? Expires, bool Secure, bool HttpOnly);

        [StructLayout(LayoutKind.Sequential)]
        private struct GList { public IntPtr Data; public IntPtr Next; public IntPtr Prev; }

        /// <summary>Runs on the GTK thread (its default main context) and waits for the result.</summary>
        private static Task<T> OnGtk<T>(Func<TaskCompletionSource<T>, bool> start)
        {
            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            Func<bool> run = () =>
            {
                try { return start(tcs); }
                catch (Exception e) { tcs.TrySetException(e); return true; }
            };
            var handle = GCHandle.Alloc(run);
            g_idle_add(&Idle, GCHandle.ToIntPtr(handle));
            return tcs.Task;
        }

        [UnmanagedCallersOnly]
        private static int Idle(IntPtr data)
        {
            var handle = GCHandle.FromIntPtr(data);
            try { ((Func<bool>)handle.Target)(); }
            finally { handle.Free(); }
            return 0; // G_SOURCE_REMOVE
        }

        public static Task SetVisible(IntPtr gtkWindow, bool visible) => OnGtk<bool>(tcs =>
        {
            if (visible) { gtk_widget_show(gtkWindow); gtk_window_present(gtkWindow); } else { gtk_widget_hide(gtkWindow); }
            tcs.TrySetResult(true);
            return true;
        });

        /// <summary>Keeps the view's cookies in a SQLite file, so logins last between runs.</summary>
        public static Task KeepCookies(IntPtr view, string file) => OnGtk<bool>(tcs =>
        {
            webkit_cookie_manager_set_persistent_storage(Manager(view), file, 1);
            tcs.TrySetResult(true);
            return true;
        });

        /// <summary>
        /// Closing the window (its X) hides it instead of destroying the view, so the add-on can still read the
        /// page and its cookies after a login; <paramref name="closed"/> is told. Lasts as long as the window.
        /// </summary>
        public static Task HideOnClose(IntPtr gtkWindow, Action closed) => OnGtk<bool>(tcs =>
        {
            var handle = GCHandle.Alloc(closed);
            g_signal_connect_data(gtkWindow, "delete-event", &OnDelete, GCHandle.ToIntPtr(handle), IntPtr.Zero, 0);
            tcs.TrySetResult(true);
            return true;
        });

        [UnmanagedCallersOnly]
        private static int OnDelete(IntPtr widget, IntPtr gdkEvent, IntPtr data)
        {
            gtk_widget_hide(widget);
            try
            {
                ((Action)GCHandle.FromIntPtr(data).Target)();
            }
            catch
            {
            }

            return 1; // handled: don't destroy
        }

        /// <summary>Asks the window to close, as its X does (tests).</summary>
        public static Task RequestClose(IntPtr gtkWindow) => OnGtk<bool>(tcs =>
        {
            gtk_window_close(gtkWindow);
            tcs.TrySetResult(true);
            return true;
        });

        private static IntPtr Manager(IntPtr view) => webkit_web_context_get_cookie_manager(webkit_web_view_get_context(view));

        private static string Str(IntPtr p) => p == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(p);

        public static Task<List<Cookie>> GetCookies(IntPtr view) => OnGtk<List<Cookie>>(tcs =>
        {
            var handle = GCHandle.Alloc(tcs);
            webkit_cookie_manager_get_all_cookies(Manager(view), IntPtr.Zero, &GotCookies, GCHandle.ToIntPtr(handle));
            return true;
        });

        [UnmanagedCallersOnly]
        private static void GotCookies(IntPtr source, IntPtr result, IntPtr data)
        {
            var handle = GCHandle.FromIntPtr(data);
            var tcs = (TaskCompletionSource<List<Cookie>>)handle.Target;
            handle.Free();
            var list = webkit_cookie_manager_get_all_cookies_finish(source, result, out var error);
            var cookies = new List<Cookie>();
            for (var node = list; node != IntPtr.Zero; node = ((GList*)node)->Next)
            {
                var c = ((GList*)node)->Data;
                var expires = soup_cookie_get_expires(c);
                cookies.Add(new Cookie(Str(soup_cookie_get_name(c)), Str(soup_cookie_get_value(c)), Str(soup_cookie_get_domain(c)), Str(soup_cookie_get_path(c)),
                    expires == IntPtr.Zero ? null : DateTimeOffset.FromUnixTimeSeconds(g_date_time_to_unix(expires)).UtcDateTime, soup_cookie_get_secure(c) != 0, soup_cookie_get_http_only(c) != 0));
                soup_cookie_free(c);
            }
            if (list != IntPtr.Zero) g_list_free(list);
            tcs.TrySetResult(cookies);
        }

        public static Task<bool> AddCookie(IntPtr view, Cookie cookie) => OnGtk<bool>(tcs =>
        {
            var c = soup_cookie_new(cookie.Name, cookie.Value ?? string.Empty, cookie.Domain, string.IsNullOrEmpty(cookie.Path) ? "/" : cookie.Path, -1);
            if (cookie.Expires is DateTime expires)
            {
                var dt = g_date_time_new_from_unix_utc(new DateTimeOffset(expires.ToUniversalTime()).ToUnixTimeSeconds());
                soup_cookie_set_expires(c, dt);
                g_date_time_unref(dt);
            }
            soup_cookie_set_secure(c, cookie.Secure ? 1 : 0);
            soup_cookie_set_http_only(c, cookie.HttpOnly ? 1 : 0);
            var handle = GCHandle.Alloc((tcs, c));
            webkit_cookie_manager_add_cookie(Manager(view), c, IntPtr.Zero, &Added, GCHandle.ToIntPtr(handle));
            return true;
        });

        [UnmanagedCallersOnly]
        private static void Added(IntPtr source, IntPtr result, IntPtr data)
        {
            var handle = GCHandle.FromIntPtr(data);
            var (tcs, cookie) = ((TaskCompletionSource<bool>, IntPtr))handle.Target;
            handle.Free();
            var ok = webkit_cookie_manager_add_cookie_finish(source, result, out _) != 0;
            soup_cookie_free(cookie);
            tcs.TrySetResult(ok);
        }

        public static Task<bool> DeleteCookie(IntPtr view, Cookie cookie) => OnGtk<bool>(tcs =>
        {
            var c = soup_cookie_new(cookie.Name, cookie.Value ?? string.Empty, cookie.Domain, string.IsNullOrEmpty(cookie.Path) ? "/" : cookie.Path, -1);
            var handle = GCHandle.Alloc((tcs, c));
            webkit_cookie_manager_delete_cookie(Manager(view), c, IntPtr.Zero, &Deleted, GCHandle.ToIntPtr(handle));
            return true;
        });

        [UnmanagedCallersOnly]
        private static void Deleted(IntPtr source, IntPtr result, IntPtr data)
        {
            var handle = GCHandle.FromIntPtr(data);
            var (tcs, cookie) = ((TaskCompletionSource<bool>, IntPtr))handle.Target;
            handle.Free();
            var ok = webkit_cookie_manager_delete_cookie_finish(source, result, out _) != 0;
            soup_cookie_free(cookie);
            tcs.TrySetResult(ok);
        }
    }
}
