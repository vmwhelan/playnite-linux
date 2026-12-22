using Newtonsoft.Json.Linq;
using Playnite.Common;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Playnite.Libraries
{
    /// <summary>The stores Heroic Games Launcher manages, with Heroic's runner names.</summary>
    public enum HeroicStore
    {
        /// <summary>Epic Games Store, through Legendary.</summary>
        Epic,
        /// <summary>GOG, through Heroic's gogdl.</summary>
        Gog,
        /// <summary>Amazon Games, through Nile.</summary>
        Amazon,
        /// <summary>Games added to Heroic by hand.</summary>
        Sideload
    }

    /// <summary>
    /// Games from Heroic Games Launcher (native or Flatpak), read from its local files: the
    /// library caches list everything owned, the runners' install files say what is installed.
    /// One instance per store. Epic, GOG and Amazon use upstream Playnite's library ids and
    /// game ids, so a library brought over from Windows matches up. Games start through
    /// Heroic (heroic://launch), so its Wine/Proton settings apply; installing is done in Heroic.
    /// </summary>
    public class HeroicLibrary : LocalLibraryPlugin
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private const string flatpakId = "com.heroicgameslauncher.hgl";

        public static readonly Guid EpicId = Guid.Parse("00000002-DBD1-46C6-B5D0-B1BA559D10E4");
        public static readonly Guid GogId = Guid.Parse("AEBE8B7C-6DC3-4A66-AF31-E7375C6B5E9E");
        public static readonly Guid AmazonId = Guid.Parse("402674cd-4af6-4886-b6ec-0e695bfa0688");
        public static readonly Guid SideloadId = Guid.Parse("5B1E7C3A-9F2D-4C1B-8E6A-3D4F5A6B7C8D");

        private readonly string[] candidates;
        private string configDir;
        private bool searched;

        public HeroicStore Store { get; }

        public override Guid Id => Store switch
        {
            HeroicStore.Epic => EpicId,
            HeroicStore.Gog => GogId,
            HeroicStore.Amazon => AmazonId,
            _ => SideloadId
        };

        public override string Name => Store switch
        {
            HeroicStore.Epic => "Epic",
            HeroicStore.Gog => "GOG",
            HeroicStore.Amazon => "Amazon",
            _ => "Heroic"
        };

        public override string Launcher => "Heroic";

        /// <summary>Heroic's runner name, used in heroic://launch.</summary>
        public string Runner => Store switch
        {
            HeroicStore.Epic => "legendary",
            HeroicStore.Gog => "gog",
            HeroicStore.Amazon => "nile",
            _ => "sideload"
        };

        /// <summary>The Lutris service that lists the same store's games.</summary>
        public string LutrisService => Store switch
        {
            HeroicStore.Epic => "egs",
            HeroicStore.Gog => "gog",
            HeroicStore.Amazon => "amazon",
            _ => null
        };

        public HeroicLibrary(HeroicStore store) : this(store, null)
        {
        }

        /// <param name="configDir">Heroic's config folder (holding store_cache); null to find it.</param>
        public HeroicLibrary(HeroicStore store, string configDir)
        {
            Store = store;
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var xdgConfig = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            candidates = configDir != null
                ? new[] { configDir }
                : new[]
                {
                    Path.Combine(xdgConfig.IsNullOrEmpty() ? Path.Combine(home, ".config") : xdgConfig, "heroic"),
                    Path.Combine(home, ".var/app", flatpakId, "config/heroic")
                };
        }

        private string ConfigDir
        {
            get
            {
                if (!searched)
                {
                    searched = true;
                    configDir = candidates.FirstOrDefault(Directory.Exists);
                }

                return configDir;
            }
        }

        private string LibraryFile => Store switch
        {
            HeroicStore.Epic => Path.Combine(ConfigDir, "store_cache", "legendary_library.json"),
            HeroicStore.Gog => Path.Combine(ConfigDir, "store_cache", "gog_library.json"),
            HeroicStore.Amazon => Path.Combine(ConfigDir, "store_cache", "nile_library.json"),
            _ => Path.Combine(ConfigDir, "sideload_apps", "library.json")
        };

        private string InstalledFile => Store switch
        {
            HeroicStore.Epic => Path.Combine(ConfigDir, "legendaryConfig", "legendary", "installed.json"),
            HeroicStore.Gog => Path.Combine(ConfigDir, "gog_store", "installed.json"),
            HeroicStore.Amazon => Path.Combine(ConfigDir, "nile_config", "nile", "installed.json"),
            _ => null
        };

        public override bool IsAvailable => ConfigDir != null && (File.Exists(LibraryFile) || (InstalledFile != null && File.Exists(InstalledFile)));

        private static JToken ReadJson(string path)
        {
            if (path == null || !File.Exists(path))
            {
                return null;
            }

            try
            {
                return JToken.Parse(File.ReadAllText(path));
            }
            catch (Exception e)
            {
                logger.Warn(e, $"Failed to read Heroic file {path}");
                return null;
            }
        }

        /// <summary>Installed games: id → (install folder, platform).</summary>
        private Dictionary<string, (string path, string platform)> ReadInstalled()
        {
            var installed = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
            var json = ReadJson(InstalledFile);
            IEnumerable<JToken> entries = Store switch
            {
                // {"AppName": {"app_name", "install_path", "platform", "is_dlc"}}
                HeroicStore.Epic => (json as JObject)?.Properties().Select(a => a.Value),
                // {"installed": [{"appName", "install_path", "platform", "is_dlc"}]}
                HeroicStore.Gog => json?["installed"] as JArray,
                // [{"id", "path"}]
                HeroicStore.Amazon => json as JArray,
                _ => null
            } ?? Enumerable.Empty<JToken>();

            foreach (var entry in entries.OfType<JObject>())
            {
                if (entry["is_dlc"]?.Value<bool>() == true)
                {
                    continue;
                }

                var id = (string)(entry["app_name"] ?? entry["appName"] ?? entry["id"]);
                var path = (string)(entry["install_path"] ?? entry["path"]);
                if (!id.IsNullOrEmpty())
                {
                    installed[id] = (path, (string)entry["platform"]);
                }
            }

            return installed;
        }

        protected override IEnumerable<GameMetadata> Scan(CancellationToken cancelToken)
        {
            var installed = ReadInstalled();
            var library = ReadJson(LibraryFile);
            // legendary/nile: {"library": [...]}, gog and sideload: {"games": [...]}
            var owned = (library?["library"] ?? library?["games"]) as JArray ?? new JArray();
            var games = new List<GameMetadata>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in owned.OfType<JObject>())
            {
                cancelToken.ThrowIfCancellationRequested();
                var id = (string)(entry["app_name"] ?? entry["appName"]);
                var title = (string)entry["title"];
                if (id.IsNullOrEmpty() || title.IsNullOrWhiteSpace() || !seen.Add(id) ||
                    entry["is_dlc"]?.Value<bool>() == true || (entry["install"]?["is_dlc"])?.Value<bool>() == true)
                {
                    continue;
                }

                var isInstalled = Store == HeroicStore.Sideload ? entry["is_installed"]?.Value<bool>() != false : installed.ContainsKey(id);
                installed.TryGetValue(id, out var install);
                var path = isInstalled ? install.path ?? (string)entry["install"]?["install_path"] ?? (string)entry["folder_name"] : null;
                var platform = install.platform ?? (string)entry["install"]?["platform"];
                games.Add(new GameMetadata
                {
                    GameId = id,
                    Name = title.Trim(),
                    IsInstalled = isInstalled,
                    InstallDirectory = path.IsNullOrEmpty() ? null : path,
                    Source = new MetadataNameProperty(Name),
                    Platforms = MapPlatform(platform),
                    Developers = ((string)entry["developer"]).IsNullOrWhiteSpace() ? null :
                        new HashSet<MetadataProperty> { new MetadataNameProperty(((string)entry["developer"]).Trim()) }
                });
            }

            // Installed games missing from the library cache (e.g. Heroic never refreshed it).
            foreach (var (id, install) in installed.Where(a => !seen.Contains(a.Key)))
            {
                games.Add(new GameMetadata
                {
                    GameId = id,
                    Name = Path.GetFileName(install.path?.TrimEnd('/')) ?? id,
                    IsInstalled = true,
                    InstallDirectory = install.path,
                    Source = new MetadataNameProperty(Name),
                    Platforms = MapPlatform(install.platform)
                });
            }

            return games;
        }

        private static HashSet<MetadataProperty> MapPlatform(string platform)
        {
            return platform?.ToLowerInvariant() switch
            {
                "linux" => new HashSet<MetadataProperty> { new MetadataSpecProperty("pc_linux") },
                "windows" or "win32" or "win64" => new HashSet<MetadataProperty> { new MetadataSpecProperty("pc_windows") },
                "mac" or "osx" => new HashSet<MetadataProperty> { new MetadataSpecProperty("macintosh") },
                _ => null
            };
        }

        public override bool? IsGameInstalled(Game game)
        {
            return Store == HeroicStore.Sideload ? null : ReadInstalled().ContainsKey(game.GameId);
        }

        public override bool CanOpenClient => IsAvailable;

        /// <summary>Heroic's link handler brings its window up.</summary>
        public override void OpenClient() => Playnite.Common.ProcessStarter.StartUrl("heroic://");

        /// <summary>heroic://launch?appName=…&amp;runner=… (Heroic 2.9 and later).</summary>
        public string GetLaunchUrl(Game game) => $"heroic://launch?appName={Uri.EscapeDataString(game.GameId)}&runner={Runner}";

        public override AutomaticPlayController GetPlayController(Game game)
        {
            var trackDir = !game.InstallDirectory.IsNullOrEmpty() && Directory.Exists(game.InstallDirectory);
            return new AutomaticPlayController(game)
            {
                Name = "Play",
                Type = AutomaticPlayActionType.Url,
                Path = GetLaunchUrl(game),
                // Heroic starts the game itself; its install folder tells when it runs.
                TrackingMode = trackDir ? TrackingMode.Directory : TrackingMode.Default,
                TrackingPath = trackDir ? game.InstallDirectory : null
            };
        }
    }
}
