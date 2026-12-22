using Playnite.Plugins;
using Playnite.SDK;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;

namespace Playnite.Linux.Addons
{
    public enum AddonState
    {
        /// <summary>Loaded and running.</summary>
        Loaded,
        /// <summary>Switched off in Settings › Add-ons.</summary>
        Disabled,
        /// <summary>Made for something this port can't run (Windows Playnite's WPF, PowerShell scripts).</summary>
        Unsupported,
        /// <summary>Tried and failed.</summary>
        Failed
    }

    /// <summary>An installed add-on: its manifest, what became of it and the plugins it gave.</summary>
    public class AddonInfo
    {
        public ExtensionManifest Manifest { get; init; }
        public AddonState State { get; set; }
        /// <summary>Why it isn't loaded (Unsupported or Failed), in words for the user.</summary>
        public string Reason { get; set; }
        public List<Plugin> Plugins { get; } = new();

        public string Id => Manifest.Id;
        public string Name => Manifest.Name.IsNullOrWhiteSpace() ? Manifest.Id : Manifest.Name;
    }

    /// <summary>
    /// Loads add-ons the way upstream's ExtensionFactory does (extension.yaml with Id, Module, Type; plugin classes
    /// built with Playnite's SDK, created with an IPlayniteAPI), for .NET 10. Each add-on gets its own load context:
    /// its own libraries come from its folder, while Playnite's SDK, the core and anything Playnite already uses
    /// (Avalonia, the MVVM toolkit...) are shared, so their types are the same ones Playnite knows. Add-ons made for
    /// Windows Playnite load only if they don't use WPF or Windows Forms.
    /// </summary>
    public class AddonLoader
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        /// <summary>Assemblies an add-on made for Windows Playnite brings in for its UI; none exist here.</summary>
        public static readonly string[] WindowsUiAssemblies =
        {
            "PresentationFramework", "PresentationCore", "WindowsBase", "System.Windows.Forms", "System.Xaml", "PresentationFramework.Aero2"
        };

        private sealed class AddonLoadContext : AssemblyLoadContext
        {
            private readonly string folder;

            public AddonLoadContext(string name, string folder) : base($"Addon {name}")
            {
                this.folder = folder;
            }

            protected override Assembly Load(AssemblyName name)
            {
                // Shared with Playnite: whatever the default context has or can find (whatever version the add-on was built against).
                var shared = Default.Assemblies.FirstOrDefault(a => string.Equals(a.GetName().Name, name.Name, StringComparison.OrdinalIgnoreCase));
                if (shared != null)
                {
                    return shared;
                }

                var appFile = Path.Combine(AppContext.BaseDirectory, name.Name + ".dll");
                if (File.Exists(appFile))
                {
                    // By name only: an add-on built against a newer SDK still gets Playnite's own.
                    return Default.LoadFromAssemblyName(new AssemblyName(name.Name));
                }

                var own = Path.Combine(folder, name.Name + ".dll");
                return File.Exists(own) ? LoadFromAssemblyPath(own) : null;
            }
        }

        /// <summary>
        /// Finds the add-ons (user folder, the program's folder and the developer folders) and loads those not
        /// disabled. <paramref name="api"/> makes the IPlayniteAPI each plugin is created with.
        /// </summary>
        public List<AddonInfo> LoadAll(ISet<string> disabled, Func<ExtensionManifest, IPlayniteAPI> api, List<string> developerPaths = null)
        {
            var result = new List<AddonInfo>();
            List<ExtensionManifest> manifests;
            try
            {
                manifests = ExtensionFactory.GetInstalledManifests(developerPaths);
            }
            catch (Exception e)
            {
                logger.Error(e, "Failed to list add-ons.");
                return result;
            }

            var loadedIds = new HashSet<Guid>();
            foreach (var manifest in manifests.Where(a => !BuiltinExtensions.BuiltinExtensionIds.Contains(a.Id)))
            {
                var info = new AddonInfo { Manifest = manifest };
                result.Add(info);
                if (disabled?.Contains(manifest.Id) == true)
                {
                    info.State = AddonState.Disabled;
                    continue;
                }

                Load(info, api, loadedIds);
                if (info.State == AddonState.Loaded)
                {
                    logger.Info($"Loaded add-on {info.Name} {manifest.Version}: {string.Join(", ", info.Plugins.Select(a => a.GetType().Name))}");
                }
                else
                {
                    logger.Warn($"Add-on {info.Name} not loaded ({info.State}): {info.Reason}");
                }
            }

            return result;
        }

        public void Load(AddonInfo info, Func<ExtensionManifest, IPlayniteAPI> api, ISet<Guid> loadedIds = null)
        {
            var manifest = info.Manifest;
            if (manifest.Type == ExtensionType.Script)
            {
                info.State = AddonState.Unsupported;
                info.Reason = "It's a PowerShell script add-on; this version of Playnite runs only add-ons built as .NET assemblies.";
                return;
            }

            if (manifest.Module.IsNullOrWhiteSpace())
            {
                info.State = AddonState.Failed;
                info.Reason = "Its extension.yaml names no Module (the add-on's .dll).";
                return;
            }

            var path = Path.Combine(manifest.DirectoryPath, manifest.Module);
            if (!File.Exists(path))
            {
                info.State = AddonState.Failed;
                info.Reason = $"Its module {manifest.Module} isn't in {manifest.DirectoryPath}.";
                return;
            }

            try
            {
                var context = new AddonLoadContext(manifest.Id, manifest.DirectoryPath);
                var assembly = context.LoadFromAssemblyPath(path);
                var references = assembly.GetReferencedAssemblies();
                var windowsUi = references.Select(a => a.Name).Where(a => WindowsUiAssemblies.Contains(a, StringComparer.OrdinalIgnoreCase)).ToList();
                if (windowsUi.Count > 0)
                {
                    info.State = AddonState.Unsupported;
                    info.Reason = $"It was made for Windows Playnite and uses Windows-only UI ({string.Join(", ", windowsUi)}). Its author would need to build it for Playnite on Linux.";
                    return;
                }

                if (!references.Any(a => a.Name == "Playnite.SDK"))
                {
                    info.State = AddonState.Failed;
                    info.Reason = "Its module doesn't use Playnite's SDK.";
                    return;
                }

                Type[] types;
                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException e)
                {
                    var first = e.LoaderExceptions.FirstOrDefault(a => a != null);
                    throw new InvalidOperationException(Describe(first) ?? e.Message, e);
                }

                foreach (var type in types.Where(a => !a.IsAbstract && !a.IsInterface && typeof(Plugin).IsAssignableFrom(a)))
                {
                    if (!(typeof(GenericPlugin).IsAssignableFrom(type) || typeof(LibraryPlugin).IsAssignableFrom(type) || typeof(MetadataPlugin).IsAssignableFrom(type)))
                    {
                        continue;
                    }

                    var ignore = Attribute.IsDefined(type, typeof(IgnorePluginAttribute));
                    var load = Attribute.IsDefined(type, typeof(LoadPluginAttribute));
                    if (ignore && !load)
                    {
                        continue;
                    }

                    Plugin plugin;
                    try
                    {
                        plugin = (Plugin)Activator.CreateInstance(type, api(manifest));
                    }
                    catch (TargetInvocationException e) when (e.InnerException != null)
                    {
                        throw new InvalidOperationException($"{type.Name} failed to start: {Describe(e.InnerException)}", e.InnerException);
                    }

                    if (plugin.Id == Guid.Empty)
                    {
                        logger.Error($"Plugin {type} has no id, skipped.");
                        continue;
                    }

                    if (loadedIds != null && !loadedIds.Add(plugin.Id))
                    {
                        logger.Warn($"Plugin {plugin.Id} ({type}) is already loaded, skipped.");
                        plugin.Dispose();
                        continue;
                    }

                    info.Plugins.Add(plugin);
                }

                if (info.Plugins.Count == 0)
                {
                    info.State = AddonState.Failed;
                    info.Reason = "Its module has no plugin class (GenericPlugin, LibraryPlugin or MetadataPlugin).";
                    return;
                }

                info.State = AddonState.Loaded;
            }
            catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
            {
                logger.Error(e, $"Failed to load add-on {info.Name} from {path}");
                foreach (var plugin in info.Plugins)
                {
                    try { plugin.Dispose(); } catch { }
                }

                info.Plugins.Clear();
                info.State = AddonState.Failed;
                info.Reason = Describe(e);
            }
        }

        private static string Describe(Exception e) => e switch
        {
            null => null,
            FileNotFoundException f when f.FileName != null => $"It needs {new AssemblyName(f.FileName).Name}, which isn't available here.",
            BadImageFormatException => "Its module isn't a .NET assembly this version can load.",
            InvalidOperationException { InnerException: not null } i => i.Message,
            _ => e.Message
        };
    }
}
