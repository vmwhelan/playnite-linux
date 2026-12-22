using Avalonia.Controls;
using Avalonia.Headless;
using Playnite.Linux.Addons;
using Playnite.UI.ViewModels;
using Playnite.UI.Views;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Threading.Tasks;

namespace Playnite.UI.Snapshots
{
    internal static partial class Program
    {
        /// <summary>A minimal .NET assembly whose only content is references to these assemblies (for package checks).</summary>
        private static byte[] ModuleReferencing(string name, params string[] references)
        {
            var metadata = new MetadataBuilder();
            metadata.AddModule(0, metadata.GetOrAddString(name + ".dll"), metadata.GetOrAddGuid(Guid.NewGuid()), default, default);
            metadata.AddAssembly(metadata.GetOrAddString(name), new Version(1, 0), default, default, 0, AssemblyHashAlgorithm.Sha1);
            foreach (var reference in references)
            {
                metadata.AddAssemblyReference(metadata.GetOrAddString(reference), new Version(4, 0), default, default, 0, default);
            }

            metadata.AddTypeDefinition(default, default, metadata.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
            var pe = new ManagedPEBuilder(new PEHeaderBuilder(imageCharacteristics: Characteristics.Dll), new MetadataRootBuilder(metadata), new BlobBuilder());
            var blob = new BlobBuilder();
            pe.Serialize(blob);
            return blob.ToArray();
        }

        private static byte[] Package(string manifest, params (string name, byte[] content)[] files)
        {
            using var stream = new MemoryStream();
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
            {
                void Add(string name, byte[] content)
                {
                    using var entry = zip.CreateEntry(name).Open();
                    entry.Write(content);
                }

                Add("extension.yaml", Encoding.UTF8.GetBytes(manifest));
                foreach (var (name, content) in files)
                {
                    Add(name, content);
                }
            }

            return stream.ToArray();
        }

        /// <summary>Waits for a task that needs the UI thread, running the dispatcher meanwhile.</summary>
        private static void Await(Task task)
        {
            using var done = new System.Threading.CancellationTokenSource();
            task.ContinueWith(_ => done.Cancel());
            done.CancelAfter(TimeSpan.FromSeconds(30));
            Avalonia.Threading.Dispatcher.UIThread.MainLoop(done.Token);
            task.GetAwaiter().GetResult();
        }

        private static bool AddonBrowserTest(string outDir)
        {
            var ok = true;
            var sdk = SDK.SdkVersions.SDKVersion.ToString(3);
            var sampleDir = Path.Combine(AppContext.BaseDirectory, "SampleAddon");
            var sampleManifest = File.ReadAllText(Path.Combine(sampleDir, "extension.yaml")).Replace("PlayniteLinux_SampleAddon", "PlayniteLinux_BrowserSample");
            var packages = new Dictionary<string, byte[]>
            {
                ["/files/good.pext"] = Package(sampleManifest, ("SampleAddon.dll", File.ReadAllBytes(Path.Combine(sampleDir, "SampleAddon.dll")))),
                ["/files/wpf.pext"] = Package("Id: Wpf_Addon\nName: WPF Add-on\nAuthor: Test\nVersion: 1.0\nModule: WpfAddon.dll\nType: GenericPlugin\n",
                    ("WpfAddon.dll", ModuleReferencing("WpfAddon", "mscorlib", "Playnite.SDK", "PresentationFramework", "WindowsBase"))),
                ["/files/script.pext"] = Package("Id: Script_Addon\nName: Script Add-on\nAuthor: Test\nVersion: 1.0\nModule: Script.psm1\nType: Script\n", ("Script.psm1", Encoding.UTF8.GetBytes("function x {}"))),
                ["/files/old.pext"] = Package(sampleManifest),
            };

            var requests = new List<string>();
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            var root = $"http://127.0.0.1:{port}";
            var listener = new HttpListener();
            listener.Prefixes.Add(root + "/");
            listener.Start();
            string Installer(string id, string file, string api) =>
                $"{{\"data\":{{\"addonId\":\"{id}\",\"packages\":[{{\"version\":\"1.0\",\"packageUrl\":\"{root}{file}\",\"requiredApiVersion\":\"{api}\"}}]}}}}";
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
                    var query = context.Request.QueryString;
                    lock (requests)
                    {
                        requests.Add(context.Request.Url.PathAndQuery);
                    }

                    byte[] body;
                    if (packages.TryGetValue(path, out var package))
                    {
                        body = package;
                    }
                    else
                    {
                        var text = path switch
                        {
                            "/api/addons" when query["type"] == "GameLibrary" =>
                                "{\"data\":[{\"addonId\":\"good\",\"name\":\"Good Add-on\",\"author\":\"Ann\",\"type\":0,\"shortDescription\":\"Runs everywhere\"}," +
                                "{\"addonId\":\"banned\",\"name\":\"Banned Add-on\",\"type\":0}]}",
                            "/api/addons" when query["type"] == "Generic" =>
                                "{\"data\":[{\"addonId\":\"wpf\",\"name\":\"WPF Add-on\",\"type\":\"Generic\",\"tags\":[\"windows\"]}," +
                                "{\"addonId\":\"script\",\"name\":\"Script Add-on\",\"type\":2},{\"addonId\":\"old\",\"name\":\"Old Add-on\",\"type\":2}," +
                                "{\"addonId\":\"theme\",\"name\":\"A Theme\",\"type\":3}]}",
                            "/api/addons" => "{\"data\":[]}",
                            "/api/addons/blacklist" => "{\"data\":[\"banned\"]}",
                            "/api/addons/installer" => query["addonId"] switch
                            {
                                "good" => Installer("good", "/files/good.pext", sdk),
                                "wpf" => Installer("wpf", "/files/wpf.pext", sdk),
                                "script" => Installer("script", "/files/script.pext", sdk),
                                _ => Installer("old", "/files/old.pext", "5.0.0"),
                            },
                            _ => null
                        };
                        if (text == null)
                        {
                            context.Response.StatusCode = 404;
                            context.Response.Close();
                            continue;
                        }

                        body = Encoding.UTF8.GetBytes(text);
                    }

                    context.Response.OutputStream.Write(body);
                    context.Response.Close();
                }
            });

            var installed = Path.Combine(PlaynitePaths.ExtensionsUserDataPath, "PlayniteLinux_BrowserSample");
            try
            {
                if (File.Exists(AddonBrowserViewModel.ChecksFile)) File.Delete(AddonBrowserViewModel.ChecksFile);
                var model = new AddonBrowserViewModel(new AddonCatalog(root + "/api"), new[] { "old" });
                ok &= Check(requests.Count == 0, "nothing is fetched until the browser loads");
                Await(model.Load());
                var names = model.Items.Select(a => a.Name).ToList();
                ok &= Check(names.SequenceEqual(new[] { "Good Add-on", "Old Add-on", "Script Add-on", "WPF Add-on" }),
                    $"the catalog lists the extensions by name, without blocklisted ones or themes ({string.Join(", ", names)})");
                ok &= Check(model.Items.Single(a => a.Name == "Old Add-on").IsInstalled, "installed add-ons are marked");

                var window = new AddonBrowserWindow { DataContext = model };
                window.Show();
                model.Selected = model.Items[0];
                Pump(300);
                Snapshot(window, Path.Combine(outDir, "addon-browser.png"));

                model.SearchText = "windows";
                ok &= Check(model.Items.Count == 1 && model.Items[0].Name == "WPF Add-on", "search covers tags");
                model.SearchText = string.Empty;

                (bool installed, string message) Install(string name)
                {
                    model.Selected = model.Items.Single(a => a.Name == name);
                    Await(model.InstallCommand.ExecuteAsync(null));
                    return (model.Selected.IsInstalled, model.Selected.Status);
                }

                var wpf = Install("WPF Add-on");
                ok &= Check(!wpf.installed && wpf.message.Contains("can't run here") && wpf.message.Contains("PresentationFramework"),
                    $"a WPF add-on is refused, saying why ({wpf.message})");
                ok &= Check(!Directory.Exists(Path.Combine(PlaynitePaths.ExtensionsUserDataPath, "Wpf_Addon")), "and isn't installed");
                ok &= Check(model.Items.Single(a => a.Name == "WPF Add-on").IsIncompatible, "and is marked as not running here");
                var script = Install("Script Add-on");
                ok &= Check(!script.installed && script.message.Contains("PowerShell"), $"a script add-on is refused ({script.message})");
                var old = Install("Old Add-on");
                ok &= Check(old.message.Contains("no package for this version"), $"an add-on without a package for this SDK is refused ({old.message})");
                var good = Install("Good Add-on");
                ok &= Check(good.installed && good.message.Contains("Restart Playnite") && File.Exists(Path.Combine(installed, "SampleAddon.dll")),
                    $"an add-on built for this SDK is checked and installed ({good.message})");
                ok &= Check(model.InstalledSome, "the browser reports a restart is needed");
                window.Close();

                var again = new AddonBrowserViewModel(new AddonCatalog(root + "/api"), Array.Empty<string>());
                Await(again.Load());
                ok &= Check(again.Items.Single(a => a.Name == "WPF Add-on").IsIncompatible && !again.Items.Single(a => a.Name == "Good Add-on").IsIncompatible,
                    "what couldn't run is remembered next time");
                again.ShowIncompatible = false;
                ok &= Check(again.Items.All(a => !a.IsIncompatible) && again.Items.Count == 2, "and can be hidden");

                var refused = Path.Combine(Path.GetTempPath(), $"pn-wpf-{Guid.NewGuid()}.pext");
                File.WriteAllBytes(refused, packages["/files/wpf.pext"]);
                var check = AddonCatalog.CheckPackage(refused);
                File.Delete(refused);
                ok &= Check(!check.CanRun && check.AddonName == "WPF Add-on", "an add-on file is checked the same way");

                var broken = new AddonBrowserViewModel(new AddonCatalog($"http://127.0.0.1:{port}/missing"), Array.Empty<string>());
                Await(broken.Load());
                ok &= Check(broken.Status.StartsWith("The catalog couldn't be loaded") && broken.Items.Count == 0, $"a catalog that can't be reached says so ({broken.Status})");
            }
            finally
            {
                listener.Stop();
                if (Directory.Exists(installed))
                {
                    Directory.Delete(installed, true);
                }

                if (File.Exists(AddonBrowserViewModel.ChecksFile)) File.Delete(AddonBrowserViewModel.ChecksFile);
            }

            return ok;
        }
    }
}
