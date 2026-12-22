using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using Playnite.SDK;
using Playnite.SDK.Events;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Playnite.UI.Services
{
    /// <summary>Web views for add-ons: WebKitGTK through Avalonia's NativeWebDialog.</summary>
    public sealed class AddonWebViews : IWebViewFactory
    {
        public IWebView CreateOffscreenView() => new AddonWebView(new WebViewSettings(), offscreen: true);

        public IWebView CreateOffscreenView(WebViewSettings settings) => new AddonWebView(settings ?? new WebViewSettings(), offscreen: true);

        public IWebView CreateView(int width, int height) => CreateView(new WebViewSettings { WindowWidth = width, WindowHeight = height });

        public IWebView CreateView(int width, int height, Avalonia.Media.Color background) =>
            CreateView(new WebViewSettings { WindowWidth = width, WindowHeight = height, WindowBackground = background });

        public IWebView CreateView(WebViewSettings settings) => new AddonWebView(settings ?? new WebViewSettings(), offscreen: false);
    }

    /// <summary>
    /// Upstream's IWebView (CefSharp there) over WebKitGTK. The page lives in its own window: shown by Open
    /// (OpenDialog waits until it's closed), hidden otherwise, so an "offscreen" view is a window
    /// that's never shown. Cookies are kept in Playnite's data folder, so add-on logins last between runs.
    /// Usable from any thread; calls wait for the page as upstream's do.
    /// </summary>
    public sealed class AddonWebView : IWebView
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private readonly WebViewSettings settings;
        private readonly bool offscreen;
        private NativeWebDialog dialog;
        private IntPtr window;
        private IntPtr view;
        private Task ready;
        private TaskCompletionSource<bool> navigation;
        private TaskCompletionSource<bool> shown;
        private bool loaded;

        /// <summary>The WebKit data (cookies, storage, cache) of every add-on view.</summary>
        public static string DataFolder => Path.Combine(PlaynitePaths.ConfigRootPath, "webview");

        public static TimeSpan NavigationTimeout { get; set; } = TimeSpan.FromSeconds(60);

        public AddonWebView(WebViewSettings settings, bool offscreen)
        {
            this.settings = settings;
            this.offscreen = offscreen;
            if (settings.ResourceLoadedCallback != null)
            {
                logger.Warn("An add-on asked to see a web view's resources as they load; that isn't available on Linux.");
            }
        }

        public event EventHandler<WebViewLoadingChangedEventArgs> LoadingChanged;

        public bool CanExecuteJavascriptInMainFrame => loaded;

        /// <summary>Not an Avalonia window here (it's WebKitGTK's own); null.</summary>
        public Window WindowHost => null;

        public bool IsDisposed { get; private set; }

        /// <summary>Waits for an async step: in a nested loop on the UI thread, blocking elsewhere.</summary>
        private static T Sync<T>(Func<Task<T>> work) => AddonDialogs.Wait(work);

        private void Sync(Func<Task> work) => Sync(async () =>
        {
            await work();
            return true;
        });

        private Task EnsureReady()
        {
            if (IsDisposed)
            {
                throw new ObjectDisposedException(nameof(AddonWebView));
            }

            return ready ??= Create();
        }

        private async Task Create()
        {
            Directory.CreateDirectory(DataFolder);
            dialog = new NativeWebDialog { Title = "Playnite", CanUserResize = true, ShowFocused = !offscreen };
            if (!settings.UserAgent.IsNullOrWhiteSpace())
            {
                dialog.UserAgent = settings.UserAgent;
            }

            dialog.EnvironmentRequested += (_, e) =>
            {
                if (e is GtkWebViewEnvironmentRequestedEventArgs gtk)
                {
                    gtk.BaseDataDirectory = DataFolder;
                    gtk.BaseCacheDirectory = Path.Combine(PlaynitePaths.DataCachePath, "webview");
                }
            };
            var created = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            dialog.AdapterCreated += (_, _) => created.TrySetResult(true);
            dialog.NavigationStarted += (_, _) => LoadingChanged?.Invoke(this, new WebViewLoadingChangedEventArgs { IsLoading = true });
            dialog.NavigationCompleted += (_, e) =>
            {
                loaded = true;
                LoadingChanged?.Invoke(this, new WebViewLoadingChangedEventArgs { IsLoading = false });
                navigation?.TrySetResult(e.IsSuccess);
            };
            dialog.Show();
            if (await Task.WhenAny(created.Task, Task.Delay(TimeSpan.FromSeconds(20))) != created.Task)
            {
                throw new InvalidOperationException("The web view didn't start (is WebKitGTK 4.1 installed?).");
            }

            window = dialog.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            view = dialog.TryGetWebViewPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (window == IntPtr.Zero || view == IntPtr.Zero)
            {
                throw new InvalidOperationException("The web view has no WebKitGTK window.");
            }

            await GtkWebKit.SetVisible(window, false);
            await GtkWebKit.KeepCookies(view, Path.Combine(DataFolder, "cookies.sqlite"));
            await GtkWebKit.HideOnClose(window, () => Dispatcher.UIThread.Post(() => shown?.TrySetResult(true)));
            if (settings.WindowWidth > 0 && settings.WindowHeight > 0)
            {
                dialog.Resize(settings.WindowWidth, settings.WindowHeight);
            }
        }

        /// <summary>Shows the page's window (the add-on goes on).</summary>
        public void Open() => Sync(async () =>
        {
            await EnsureReady();
            shown = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            await GtkWebKit.SetVisible(window, true);
            dialog.Focus();
        });

        /// <summary>Shows the page and waits until its window is closed (by the user or <see cref="Close"/>), as a modal dialog.</summary>
        public bool? OpenDialog()
        {
            Open();
            Sync(() => shown.Task);
            return true;
        }

        public void Close()
        {
            if (window == IntPtr.Zero)
            {
                return;
            }

            Sync(async () =>
            {
                await GtkWebKit.SetVisible(window, false);
                shown?.TrySetResult(true);
            });
        }

        public void Navigate(string url) => Sync(async () =>
        {
            await EnsureReady();
            navigation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            dialog.Navigate(new Uri(url));
        });

        public void NavigateAndWait(string url) => Sync(async () =>
        {
            await EnsureReady();
            var done = navigation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            dialog.Navigate(new Uri(url));
            if (await Task.WhenAny(done.Task, Task.Delay(NavigationTimeout)) != done.Task)
            {
                logger.Warn($"Web view: {url} didn't finish loading in {NavigationTimeout.TotalSeconds} s.");
            }
        });

        private async Task<string> Script(string script)
        {
            await EnsureReady();
            return loaded ? await dialog.InvokeScript(script) ?? string.Empty : string.Empty;
        }

        public string GetPageSource() => Sync(() => Script("document.documentElement.outerHTML"));

        public Task<string> GetPageSourceAsync() => Dispatcher.UIThread.InvokeAsync(() => Script("document.documentElement.outerHTML"));

        public string GetPageText() => Sync(() => Script("document.body ? document.body.innerText : ''"));

        public Task<string> GetPageTextAsync() => Dispatcher.UIThread.InvokeAsync(() => Script("document.body ? document.body.innerText : ''"));

        public string GetCurrentAddress() => AddonHost.OnUi(() => dialog?.Source?.ToString() ?? string.Empty);

        public Task<JavaScriptEvaluationResult> EvaluateScriptAsync(string script) => Dispatcher.UIThread.InvokeAsync(async () =>
        {
            try
            {
                if (!loaded)
                {
                    return new JavaScriptEvaluationResult { Success = false, Message = "No page is loaded." };
                }

                var result = await Script(script);
                return new JavaScriptEvaluationResult { Success = true, Result = ParseResult(result) };
            }
            catch (Exception e)
            {
                return new JavaScriptEvaluationResult { Success = false, Message = e.Message };
            }
        });

        /// <summary>The script's value as a .NET value where it's plain JSON (numbers, true/false, quoted strings); the text otherwise.</summary>
        internal static object ParseResult(string result)
        {
            if (string.IsNullOrEmpty(result))
            {
                return result;
            }

            try
            {
                using var json = JsonDocument.Parse(result);
                var root = json.RootElement;
                return root.ValueKind switch
                {
                    JsonValueKind.String => root.GetString(),
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Number when root.TryGetInt32(out var i) => i,
                    JsonValueKind.Number when root.TryGetInt64(out var l) => l,
                    JsonValueKind.Number => root.GetDouble(),
                    JsonValueKind.Null => null,
                    _ => result
                };
            }
            catch (JsonException)
            {
                return result;
            }
        }

        private List<GtkWebKit.Cookie> AllCookies() => Sync(async () =>
        {
            await EnsureReady();
            return await GtkWebKit.GetCookies(view);
        });

        public List<HttpCookie> GetCookies() => AllCookies().Select(a => new HttpCookie
        {
            Name = a.Name,
            Value = a.Value,
            Domain = a.Domain,
            Path = a.Path,
            Expires = a.Expires?.ToLocalTime(),
            Secure = a.Secure,
            HttpOnly = a.HttpOnly
        }).ToList();

        private void Delete(Func<GtkWebKit.Cookie, bool> which)
        {
            var doomed = AllCookies().Where(which).ToList();
            if (doomed.Count > 0)
            {
                Sync(async () =>
                {
                    foreach (var cookie in doomed)
                    {
                        await GtkWebKit.DeleteCookie(view, cookie);
                    }
                });
            }
        }

        private static string Bare(string domain) => (domain ?? string.Empty).TrimStart('.');

        public void DeleteDomainCookies(string domain) => Delete(a => string.Equals(Bare(a.Domain), Bare(domain), StringComparison.OrdinalIgnoreCase));

        public void DeleteDomainCookiesRegex(string domainRegex)
        {
            var regex = new Regex(domainRegex, RegexOptions.IgnoreCase);
            Delete(a => regex.IsMatch(a.Domain ?? string.Empty));
        }

        public void DeleteCookies(string url, string name)
        {
            var host = new Uri(url).Host;
            Delete(a =>
            {
                var domain = Bare(a.Domain);
                var matches = host.Equals(domain, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);
                return matches && (name.IsNullOrEmpty() || a.Name == name);
            });
        }

        public void SetCookies(string url, string domain, string name, string value, string path, DateTime expires) =>
            SetCookies(url, new HttpCookie { Domain = domain, Name = name, Value = value, Path = path, Expires = expires });

        public void SetCookies(string url, HttpCookie cookie)
        {
            var domain = cookie.Domain.IsNullOrEmpty() ? new Uri(url).Host : cookie.Domain;
            var native = new GtkWebKit.Cookie(cookie.Name, cookie.Value, domain, cookie.Path.IsNullOrEmpty() ? "/" : cookie.Path,
                cookie.Expires is DateTime expires && expires > DateTime.MinValue ? expires : null, cookie.Secure, cookie.HttpOnly);
            Sync(async () =>
            {
                await EnsureReady();
                await GtkWebKit.AddCookie(view, native);
            });
        }

        public void Dispose()
        {
            if (IsDisposed)
            {
                return;
            }

            IsDisposed = true;
            AddonHost.OnUi(() =>
            {
                shown?.TrySetResult(true);
                navigation?.TrySetResult(false);
                try
                {
                    dialog?.Close();
                    dialog?.Dispose();
                }
                catch (Exception e)
                {
                    logger.Error(e, "Failed to close a web view.");
                }
            });
        }

        /// <summary>Asks the window to close as its X does (tests).</summary>
        internal Task SimulateUserClose() => GtkWebKit.RequestClose(window);

        internal bool IsShown => shown != null && !shown.Task.IsCompleted;
    }
}
