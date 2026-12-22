using Avalonia.Threading;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.UI.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite.UI.Snapshots
{
    internal static partial class Program
    {
        /// <summary>A local web server for the web view checks: a page that sets an HttpOnly cookie, and a second page.</summary>
        private static (HttpListener listener, string root) StartTestServer()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            var root = $"http://127.0.0.1:{port}/";
            var listener = new HttpListener();
            listener.Prefixes.Add(root);
            listener.Start();
            _ = Task.Run(async () =>
            {
                while (listener.IsListening)
                {
                    HttpListenerContext context;
                    try
                    {
                        context = await listener.GetContextAsync();
                    }
                    catch
                    {
                        return;
                    }

                    var path = context.Request.Url.AbsolutePath;
                    var body = path == "/done"
                        ? "<html><head><title>Done</title></head><body><p>Signed in.</p></body></html>"
                        : "<html><head><title>Sign in</title></head><body><p>Hello from the test page</p><a id='go' href='/done'>go</a></body></html>";
                    if (path == "/")
                    {
                        context.Response.AppendHeader("Set-Cookie", "session=abc123; Path=/; HttpOnly");
                    }

                    var bytes = Encoding.UTF8.GetBytes(body);
                    context.Response.ContentType = "text/html; charset=utf-8";
                    context.Response.OutputStream.Write(bytes);
                    context.Response.Close();
                }
            });
            return (listener, root);
        }

        /// <summary>Add-on web views (WebKitGTK): pages, scripts, cookies (HttpOnly too, kept between views), the window shown and closed.</summary>
        private static bool WebViewTest()
        {
            if (Environment.GetEnvironmentVariable("DISPLAY") == null && Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") == null)
            {
                Console.WriteLine("skip web views: no display");
                return true;
            }

            var (listener, root) = StartTestServer();
            var factory = new AddonWebViews();
            var ok = true;
            try
            {
                var view = factory.CreateOffscreenView();
                var loading = new List<bool>();
                view.LoadingChanged += (_, e) => loading.Add(e.IsLoading);
                view.NavigateAndWait(root);
                ok &= Check(view.GetPageSource().Contains("Hello from the test page") && view.GetPageText().Contains("Hello from the test page"),
                    "an offscreen web view loads a page; its source and text can be read");
                ok &= Check(view.GetCurrentAddress() == root && loading.Contains(true) && loading.Last() == false,
                    $"its address and LoadingChanged ({view.GetCurrentAddress()}, {string.Join(",", loading)})");
                var session = view.GetCookies().FirstOrDefault(a => a.Name == "session");
                ok &= Check(session?.Value == "abc123" && session.HttpOnly, "cookies the site set, HttpOnly ones too, can be read (add-on logins)");
                var sum = view.EvaluateScriptAsync("1 + 2");
                ok &= Check(WaitUntil(() => sum.IsCompleted) && sum.Result.Success && Equals(sum.Result.Result, 3), $"scripts run and return values ({sum.Result?.Result})");
                view.SetCookies(root, "127.0.0.1", "kept", "yes", "/", DateTime.Now.AddDays(1));
                ok &= Check(view.GetCookies().Any(a => a.Name == "kept" && a.Value == "yes"), "cookies can be set");
                view.DeleteCookies(root, "session");
                ok &= Check(view.GetCookies().All(a => a.Name != "session"), "and deleted");
                view.Dispose();

                // A new view sees the cookies the last one kept.
                var second = factory.CreateOffscreenView();
                second.NavigateAndWait(root + "done");
                ok &= Check(second.GetCookies().Any(a => a.Name == "kept"), "cookies are kept between views (and runs)");
                second.DeleteDomainCookies("127.0.0.1");
                ok &= Check(second.GetCookies().All(a => !a.Domain.TrimStart('.').Equals("127.0.0.1")), "a site's cookies can be cleared");
                second.Dispose();

                // A visible view: OpenDialog waits until its window is closed; the view stays usable.
                var visible = (AddonWebView)factory.CreateView(640, 480);
                visible.Navigate(root);
                var dialog = Task.Run(() => visible.OpenDialog());
                ok &= Check(WaitUntil(() => visible.IsShown) && !dialog.IsCompleted, "a view opened as a dialog shows its window and waits");
                visible.SimulateUserClose().Wait();
                ok &= Check(WaitUntil(() => dialog.IsCompleted) && dialog.Result == true, "closing its window ends the wait");
                ok &= Check(visible.GetPageText().Contains("Hello"), "the page is still there after the window closed (cookies, source)");

                // The usual login flow: the add-on closes the view when the site reaches a page.
                var closedByAddon = false;
                visible.LoadingChanged += (_, e) =>
                {
                    if (!e.IsLoading && visible.GetCurrentAddress().EndsWith("/done"))
                    {
                        closedByAddon = true;
                        visible.Close();
                    }
                };
                var login = Task.Run(() => visible.OpenDialog());
                WaitUntil(() => visible.IsShown);
                _ = visible.EvaluateScriptAsync("document.getElementById('go').click(); true");
                ok &= Check(WaitUntil(() => login.IsCompleted) && closedByAddon, "an add-on can close the view from LoadingChanged (login done)");
                visible.Dispose();
            }
            catch (Exception e)
            {
                ok &= Check(false, $"web views work ({e})");
            }
            finally
            {
                listener.Stop();
            }

            return ok;
        }
    }
}
