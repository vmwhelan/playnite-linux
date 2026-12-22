using Playnite.Common;
using Playnite.Plugins;
using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite.Linux.Addons
{
    /// <summary>The catalog's add-on types (it sends them as names or numbers).</summary>
    public enum CatalogAddonType
    {
        GameLibrary,
        MetadataProvider,
        Generic,
        ThemeDesktop,
        ThemeFullscreen
    }

    /// <summary>An add-on in the catalog.</summary>
    public class CatalogAddon
    {
        public string AddonId { get; set; }
        public string Name { get; set; }
        public string Author { get; set; }
        public string ShortDescription { get; set; }
        public string Description { get; set; }
        public string IconUrl { get; set; }
        public string SourceUrl { get; set; }
        public CatalogAddonType Type { get; set; }

        public string TypeName => Type switch
        {
            CatalogAddonType.GameLibrary => "Library",
            CatalogAddonType.MetadataProvider => "Metadata",
            _ => "Generic"
        };
        public List<string> Tags { get; set; } = new();
        public Dictionary<string, string> Links { get; set; } = new();
    }

    public class CatalogPackage
    {
        public string Version { get; set; }
        public string PackageUrl { get; set; }
        public string RequiredApiVersion { get; set; }
        public DateTime? ReleaseDate { get; set; }
        public List<string> Changelog { get; set; } = new();

        public Version ParsedVersion => System.Version.TryParse(Version, out var v) ? v : new Version(0, 0);
        public Version ParsedApiVersion => System.Version.TryParse(RequiredApiVersion, out var v) ? v : null;
    }

    /// <summary>What a downloaded add-on package is: whether it can run here, and why not.</summary>
    public class PackageCheck
    {
        public bool CanRun { get; init; }
        /// <summary>Why it can't run, or a caution when it can (made for Windows Playnite).</summary>
        public string Message { get; init; }
        public string AddonName { get; init; }
    }

    /// <summary>
    /// Windows Playnite's add-on catalog (api.playnite.link), contacted only when the add-on browser asks. Most of
    /// its add-ons are made for Windows; <see cref="CheckPackage"/> tells, from a downloaded package, whether one
    /// can run here, without loading it.
    /// </summary>
    public class AddonCatalog
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly JsonSerializerOptions json = new() { PropertyNameCaseInsensitive = true, NumberHandling = JsonNumberHandling.AllowReadingFromString, Converters = { new JsonStringEnumConverter() } };

        /// <summary>The extension types the browser lists (themes are made for Windows Playnite's WPF and can't be used).</summary>
        public static readonly CatalogAddonType[] ExtensionTypes = { CatalogAddonType.GameLibrary, CatalogAddonType.MetadataProvider, CatalogAddonType.Generic };

        private readonly HttpClient http;
        private readonly string root;

        public AddonCatalog(string root, HttpClient http = null)
        {
            this.root = root.TrimEnd('/');
            this.http = http ?? CreateClient();
        }

        public static string DefaultRoot => AppConfig.Get("AddonCatalogUrl");

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd($"Playnite-Linux/{Updater.CurrentVersion}");
            return client;
        }

        private sealed class Envelope<T>
        {
            public T Data { get; set; }
        }

        private async Task<T> Get<T>(string path, CancellationToken cancelToken)
        {
            var text = await http.GetStringAsync(root + path, cancelToken);
            return JsonSerializer.Deserialize<Envelope<T>>(text, json).Data;
        }

        /// <summary>The catalog's extensions (all types), by name.</summary>
        public async Task<List<CatalogAddon>> GetExtensions(CancellationToken cancelToken = default)
        {
            var all = new List<CatalogAddon>();
            foreach (var type in ExtensionTypes)
            {
                var addons = await Get<List<CatalogAddon>>($"/addons?type={type}&searchTerm=", cancelToken) ?? new List<CatalogAddon>();
                all.AddRange(addons.Where(a => ExtensionTypes.Contains(a.Type)));
            }

            var blacklist = new HashSet<string>(await Get<string[]>("/addons/blacklist", cancelToken) ?? Array.Empty<string>());
            return all.Where(a => !a.AddonId.IsNullOrEmpty() && !blacklist.Contains(a.AddonId))
                .GroupBy(a => a.AddonId).Select(g => g.First())
                .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public async Task<List<CatalogPackage>> GetPackages(string addonId, CancellationToken cancelToken = default)
        {
            var manifest = await Get<InstallerManifest>($"/addons/installer?addonId={Uri.EscapeDataString(addonId)}", cancelToken);
            return manifest?.Packages ?? new List<CatalogPackage>();
        }

        private sealed class InstallerManifest
        {
            public List<CatalogPackage> Packages { get; set; }
        }

        /// <summary>The newest package made for this SDK's major version (and not a newer SDK), as upstream picks.</summary>
        public static CatalogPackage LatestCompatible(IEnumerable<CatalogPackage> packages, Version sdk) =>
            packages.Where(a => a.ParsedApiVersion is Version api && api.Major == sdk.Major && api <= sdk && !a.PackageUrl.IsNullOrEmpty())
                .OrderByDescending(a => a.ParsedVersion).FirstOrDefault();

        /// <summary>Downloads the add-on's newest compatible package, checks it and installs it if it can run here.</summary>
        public async Task<(bool installed, string message)> Install(CatalogAddon addon, CancellationToken cancelToken = default)
        {
            var packages = await GetPackages(addon.AddonId, cancelToken);
            var package = LatestCompatible(packages, SdkVersions.SDKVersion);
            if (package == null)
            {
                return (false, $"{addon.Name} has no package for this version of Playnite's SDK ({SdkVersions.SDKVersion.ToString(2)}).");
            }

            Directory.CreateDirectory(PlaynitePaths.TempPath);
            var file = Path.Combine(PlaynitePaths.TempPath, $"{Guid.NewGuid()}.pext");
            try
            {
                await using (var stream = await http.GetStreamAsync(package.PackageUrl, cancelToken))
                await using (var target = File.Create(file))
                {
                    await stream.CopyToAsync(target, cancelToken);
                }

                var check = CheckPackage(file);
                if (!check.CanRun)
                {
                    return (false, $"{addon.Name} {package.Version} can't run here: {check.Message}");
                }

                var result = ExtensionInstaller.InstallPackedExtension(file);
                var note = check.Message.IsNullOrEmpty() ? string.Empty : " " + check.Message;
                return (true, $"{addon.Name} {package.Version} {(result.Updated ? "updated" : "installed")}. Restart Playnite to load it.{note}");
            }
            finally
            {
                try
                {
                    File.Delete(file);
                }
                catch (IOException)
                {
                }
            }
        }

        /// <summary>
        /// Reads the package's extension.yaml and its module's references (without loading it): an add-on that uses
        /// WPF or Windows Forms, or is a PowerShell script, can't run here. One built for Windows Playnite without
        /// them may; it comes with a caution.
        /// </summary>
        public static PackageCheck CheckPackage(string packagePath)
        {
            try
            {
                using var zip = ZipFile.OpenRead(packagePath);
                var manifestEntry = zip.Entries.FirstOrDefault(a => a.FullName.Equals(PlaynitePaths.ExtensionManifestFileName, StringComparison.OrdinalIgnoreCase));
                if (manifestEntry == null)
                {
                    return new PackageCheck { CanRun = false, Message = "the package has no extension.yaml." };
                }

                ExtensionManifest manifest;
                using (var reader = new StreamReader(manifestEntry.Open()))
                {
                    manifest = SDK.Data.Serialization.FromYaml<ExtensionManifest>(reader.ReadToEnd());
                }

                if (manifest.Type == ExtensionType.Script)
                {
                    return new PackageCheck { CanRun = false, AddonName = manifest.Name, Message = "it's a PowerShell script add-on, which this version doesn't run." };
                }

                var moduleEntry = zip.Entries.FirstOrDefault(a => a.FullName.Equals(manifest.Module ?? string.Empty, StringComparison.OrdinalIgnoreCase));
                if (moduleEntry == null)
                {
                    return new PackageCheck { CanRun = false, AddonName = manifest.Name, Message = $"its module {manifest.Module} isn't in the package." };
                }

                using var module = new MemoryStream();
                using (var entry = moduleEntry.Open())
                {
                    entry.CopyTo(module);
                }

                module.Position = 0;
                using var pe = new PEReader(module);
                if (!pe.HasMetadata)
                {
                    return new PackageCheck { CanRun = false, AddonName = manifest.Name, Message = "its module isn't a .NET assembly." };
                }

                var metadata = pe.GetMetadataReader();
                var references = metadata.AssemblyReferences.Select(h => metadata.GetString(metadata.GetAssemblyReference(h).Name)).ToList();
                var windowsUi = references.Where(a => AddonLoader.WindowsUiAssemblies.Contains(a, StringComparer.OrdinalIgnoreCase)).ToList();
                if (windowsUi.Count > 0)
                {
                    return new PackageCheck
                    {
                        CanRun = false,
                        AddonName = manifest.Name,
                        Message = $"it was made for Windows Playnite and uses Windows-only UI ({string.Join(", ", windowsUi)}). Its author would need to build it for Playnite on Linux."
                    };
                }

                if (!references.Contains("Playnite.SDK"))
                {
                    return new PackageCheck { CanRun = false, AddonName = manifest.Name, Message = "its module doesn't use Playnite's SDK." };
                }

                var framework = TargetFramework(metadata);
                var forWindows = references.Contains("mscorlib") || framework?.StartsWith(".NETFramework", StringComparison.OrdinalIgnoreCase) == true;
                return new PackageCheck
                {
                    CanRun = true,
                    AddonName = manifest.Name,
                    Message = forWindows ? "It was built for Windows Playnite (.NET Framework) but uses no Windows UI, so it may work; if it doesn't, Settings › Add-ons says why." : null
                };
            }
            catch (Exception e) when (e is InvalidDataException or IOException or BadImageFormatException or YamlDotNet.Core.YamlException)
            {
                logger.Error(e, $"Failed to check add-on package {packagePath}");
                return new PackageCheck { CanRun = false, Message = $"the package couldn't be read ({e.Message})." };
            }
        }

        /// <summary>The module's TargetFrameworkAttribute value (".NETFramework,Version=v4.6.2"), if any.</summary>
        private static string TargetFramework(MetadataReader metadata)
        {
            foreach (var handle in metadata.GetAssemblyDefinition().GetCustomAttributes())
            {
                var attribute = metadata.GetCustomAttribute(handle);
                if (attribute.Constructor.Kind != HandleKind.MemberReference)
                {
                    continue;
                }

                var ctor = metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor);
                if (ctor.Parent.Kind != HandleKind.TypeReference ||
                    metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)ctor.Parent).Name) != "TargetFrameworkAttribute")
                {
                    continue;
                }

                var blob = metadata.GetBlobReader(attribute.Value);
                if (blob.ReadUInt16() == 1)
                {
                    return blob.ReadSerializedString();
                }
            }

            return null;
        }
    }
}
