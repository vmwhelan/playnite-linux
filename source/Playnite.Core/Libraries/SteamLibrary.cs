using Playnite.Common;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Playnite.Libraries
{
    /// <summary>
    /// Installed games of the local Steam client (native or Flatpak), read from
    /// libraryfolders.vdf and appmanifest_*.acf, plus non-Steam games added to
    /// Steam (shortcuts.vdf, game id = Steam's 64-bit shortcut game id). Uses the same plugin id as
    /// upstream's Steam library, so Steam games in a library brought over from
    /// Windows are matched instead of duplicated.
    /// </summary>
    public class SteamLibrary : LocalLibraryPlugin
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        public static readonly Guid PluginId = Guid.Parse("CB91DFC9-B977-43BF-8E70-55F46E410FAB");

        // Runtimes and compatibility tools: installed like games, but not games.
        private static readonly HashSet<string> toolIds = new HashSet<string>
        {
            "228980", "1070560", "1391110", "1628350", "4183110", "1493710", "2180100", "1887720",
            "2348590", "2805730", "3658110", "1580130", "1420170", "1245040", "1113280", "961940",
            "930400", "858280", "250820", "1826330"
        };
        private static readonly Regex toolName = new Regex(
            @"^(Proton\b|Steam Linux Runtime|Steamworks Common Redistributables|SteamVR\b)",
            RegexOptions.IgnoreCase);

        private readonly string[] rootCandidates;
        private string root;

        public override Guid Id => PluginId;
        public override string Name => "Steam";

        public SteamLibrary() : this(null)
        {
        }

        /// <param name="steamRoot">Steam install folder; null to find it.</param>
        public SteamLibrary(string steamRoot)
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            rootCandidates = steamRoot != null
                ? new[] { steamRoot }
                : new[]
                {
                    Path.Combine(home, ".local/share/Steam"),
                    Path.Combine(home, ".steam/steam"),
                    Path.Combine(home, ".var/app/com.valvesoftware.Steam/.local/share/Steam")
                };
        }

        /// <summary>Steam Web API key; when it returns a key, scans add owned games that aren't installed.</summary>
        public Func<string> ApiKey { get; set; } = () => null;

        /// <summary>HTTP GET returning the body; replaceable for tests.</summary>
        public Func<string, string> HttpGet { get; set; } = DefaultHttpGet;

        public string Root => root ??= rootCandidates.FirstOrDefault(a => File.Exists(Path.Combine(a, "steamapps", "libraryfolders.vdf")));

        public override bool IsAvailable => Root != null;

        public static bool IsTool(string appId, string name) => toolIds.Contains(appId) || toolName.IsMatch(name ?? string.Empty);

        /// <summary>steamapps folders of every Steam library, the main one first.</summary>
        public List<string> GetLibraryFolders()
        {
            var result = new List<string> { Path.Combine(Root, "steamapps") };
            try
            {
                var folders = VdfNode.ParseFile(Path.Combine(Root, "steamapps", "libraryfolders.vdf"));
                foreach (var entry in folders.Get("libraryfolders")?.Children?.Values ?? Enumerable.Empty<VdfNode>())
                {
                    var path = entry.GetString("path") ?? entry.Value; // old format: "1" "/path"
                    if (!path.IsNullOrEmpty())
                    {
                        result.Add(Path.Combine(path, "steamapps"));
                    }
                }
            }
            catch (Exception e)
            {
                logger.Error(e, "Failed to read Steam library folders.");
            }

            return result
                .Where(Directory.Exists)
                .GroupBy(a => Linux.LinuxProc.RealPath(a) ?? a)
                .Select(a => a.First())
                .ToList();
        }

        protected override IEnumerable<GameMetadata> Scan(CancellationToken cancelToken)
        {
            var stats = ReadUserStats();
            var seen = new HashSet<string>();
            foreach (var steamapps in GetLibraryFolders())
            {
                IEnumerable<string> manifests;
                try
                {
                    manifests = Directory.EnumerateFiles(steamapps, "appmanifest_*.acf").ToList();
                }
                catch (Exception e)
                {
                    logger.Warn(e, $"Can't read Steam library {steamapps}");
                    continue;
                }

                foreach (var manifest in manifests)
                {
                    cancelToken.ThrowIfCancellationRequested();
                    var game = ReadManifest(manifest, steamapps, stats);
                    if (game != null && seen.Add(game.GameId))
                    {
                        yield return game;
                    }
                }
            }

            foreach (var shortcut in ReadShortcuts())
            {
                if (seen.Add(shortcut.GameId))
                {
                    yield return shortcut;
                }
            }

            foreach (var owned in ReadOwnedGames(stats))
            {
                if (seen.Add(owned.GameId))
                {
                    yield return owned;
                }
            }
        }

        private const ulong SteamId64Base = 76561197960265728UL;

        /// <summary>SteamID64 of the account in use (userdata folders are named by account id).</summary>
        public string GetActiveSteamId()
        {
            var name = GetActiveUserConfigDir()?.Parent?.Name;
            return ulong.TryParse(name, out var accountId) && accountId > 0 ? (SteamId64Base + accountId).ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
        }

        private static string DefaultHttpGet(string url)
        {
            using var client = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            using var response = client.GetAsync(url).GetAwaiter().GetResult();
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized || response.StatusCode == System.Net.HttpStatusCode.Forbidden)
            {
                throw new UnauthorizedAccessException("Steam rejected the Web API key.");
            }

            response.EnsureSuccessStatusCode();
            return response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        }

        /// <summary>Owned games from the Steam Web API, as not-installed entries. Empty without a key.</summary>
        private List<GameMetadata> ReadOwnedGames(Dictionary<string, (ulong playtime, DateTime? lastPlayed)> stats)
        {
            var result = new List<GameMetadata>();
            var key = ApiKey?.Invoke();
            if (key.IsNullOrWhiteSpace())
            {
                return result;
            }

            var steamId = GetActiveSteamId();
            if (steamId == null)
            {
                AddScanWarning("Steam: couldn't list games you own because no logged-in Steam account was found.");
                return result;
            }

            try
            {
                var url = "https://api.steampowered.com/IPlayerService/GetOwnedGames/v1/?format=json&include_appinfo=1&include_played_free_games=1" +
                          $"&key={Uri.EscapeDataString(key.Trim())}&steamid={steamId}";
                var games = Newtonsoft.Json.Linq.JObject.Parse(HttpGet(url))["response"]?["games"] as Newtonsoft.Json.Linq.JArray;
                if (games == null)
                {
                    // Steam answers {"response":{}} when the profile's game details are private.
                    AddScanWarning("Steam: the owned games list came back empty. Check that your Steam profile's game details aren't private.");
                    return result;
                }

                foreach (var entry in games)
                {
                    var appId = (string)entry["appid"];
                    var name = ((string)entry["name"])?.Trim();
                    if (appId.IsNullOrEmpty() || IsTool(appId, name))
                    {
                        continue;
                    }

                    var game = new GameMetadata
                    {
                        GameId = appId,
                        Name = name.IsNullOrEmpty() ? $"Steam app {appId}" : name,
                        IsInstalled = false,
                        Source = new MetadataNameProperty("Steam"),
                        // As upstream's Steam library; without it, metadata would fill in every platform the game was released on.
                        Platforms = new HashSet<MetadataProperty> { new MetadataSpecProperty("pc_windows") },
                        Links = new List<Link> { new Link("Store", $"https://store.steampowered.com/app/{appId}") },
                        CoverImage = FileOrNull(FindCachedImage(appId, "library_600x900.jpg") ?? FindCachedImage(appId, "library_capsule.jpg")),
                        BackgroundImage = FileOrNull(FindCachedImage(appId, "library_hero.jpg")),
                        Playtime = (ulong)Math.Max(0, (long?)entry["playtime_forever"] ?? 0) * 60
                    };

                    var lastPlayed = (long?)entry["rtime_last_played"] ?? 0;
                    if (lastPlayed > 0)
                    {
                        game.LastActivity = DateTimeOffset.FromUnixTimeSeconds(lastPlayed).LocalDateTime;
                    }

                    if (stats.TryGetValue(appId, out var stat) && stat.playtime > game.Playtime)
                    {
                        game.Playtime = stat.playtime;
                    }

                    result.Add(game);
                }
            }
            catch (Exception e)
            {
                // Never log the URL: it contains the key.
                logger.Warn($"Failed to list owned Steam games: {e.GetType().Name}: {e.Message}");
                AddScanWarning($"Steam: couldn't list games you own ({e.Message}). Installed games were still updated.");
            }

            return result;
        }

        /// <summary>Non-Steam shortcuts have 64-bit ids; Steam apps fit in 32 bits.</summary>
        public static bool IsShortcutId(string gameId) => ulong.TryParse(gameId, out var id) && id > uint.MaxValue;

        public override bool CanInstall(Game game) => IsAvailable && !game.IsInstalled && !IsShortcutId(game.GameId);

        public override void Install(Game game) => ProcessStarter.StartUrl($"steam://install/{game.GameId}");

        public override bool CanUninstall(Game game) => IsAvailable && game.IsInstalled && !IsShortcutId(game.GameId);

        public override void Uninstall(Game game) => ProcessStarter.StartUrl($"steam://uninstall/{game.GameId}");

        public override bool CanShutdownClient => IsAvailable;

        public override bool CanOpenClient => IsAvailable;

        public override void OpenClient() => Playnite.Common.ProcessStarter.StartUrl("steam://open/main");

        // steam://exit works for native and Flatpak Steam alike.
        public override void ShutdownClient() => ProcessStarter.StartUrl("steam://exit");

        /// <summary>Installed when some library has its manifest with the "fully installed" flag.</summary>
        public override bool? IsGameInstalled(Game game)
        {
            if (!IsAvailable || IsShortcutId(game.GameId))
            {
                return null;
            }

            foreach (var steamapps in GetLibraryFolders())
            {
                var manifest = Path.Combine(steamapps, $"appmanifest_{game.GameId}.acf");
                try
                {
                    if (File.Exists(manifest) && ((VdfNode.ParseFile(manifest).Get("AppState")?.GetLong("StateFlags") ?? 0) & 4) != 0)
                    {
                        return true;
                    }
                }
                catch (Exception e)
                {
                    // Steam may be rewriting the file; the next check will see it.
                    logger.Debug($"Couldn't read {manifest}: {e.Message}");
                }
            }

            return false;
        }

        /// <summary>Game id Steam uses in steam://rungameid/ for a non-Steam shortcut.</summary>
        public static string GetShortcutGameId(uint appId) => (((ulong)appId << 32) | 0x02000000UL).ToString(System.Globalization.CultureInfo.InvariantCulture);

        private DirectoryInfo GetActiveUserConfigDir()
        {
            try
            {
                // The account whose config changed last is the one in use.
                return new DirectoryInfo(Path.Combine(Root, "userdata"))
                    .EnumerateDirectories()
                    .Select(a => new DirectoryInfo(Path.Combine(a.FullName, "config")))
                    .Where(a => a.Exists)
                    .OrderByDescending(a => File.Exists(Path.Combine(a.FullName, "localconfig.vdf"))
                        ? File.GetLastWriteTimeUtc(Path.Combine(a.FullName, "localconfig.vdf"))
                        : a.LastWriteTimeUtc)
                    .FirstOrDefault();
            }
            catch
            {
                return null;
            }
        }

        private static string Unquote(string value) => value?.Trim().Trim('"');

        private IEnumerable<GameMetadata> ReadShortcuts()
        {
            var config = GetActiveUserConfigDir();
            var path = config == null ? null : Path.Combine(config.FullName, "shortcuts.vdf");
            if (path == null || !File.Exists(path))
            {
                return Enumerable.Empty<GameMetadata>();
            }

            var result = new List<GameMetadata>();
            try
            {
                var shortcuts = VdfNode.ParseBinary(File.ReadAllBytes(path)).Get("shortcuts");
                foreach (var entry in shortcuts?.Children?.Values ?? Enumerable.Empty<VdfNode>())
                {
                    var name = entry.GetString("AppName");
                    var exe = Unquote(entry.GetString("Exe"));
                    if (name.IsNullOrEmpty() || exe.IsNullOrEmpty() || entry.GetLong("IsHidden") == 1 ||
                        !uint.TryParse(entry.GetString("appid"), out var appId))
                    {
                        continue;
                    }

                    var startDir = Unquote(entry.GetString("StartDir"));
                    if (startDir.IsNullOrEmpty() && exe.StartsWith("/"))
                    {
                        startDir = Path.GetDirectoryName(exe);
                    }

                    var grid = Path.Combine(config.FullName, "grid");
                    string art(string suffix) => new[] { ".jpg", ".png", ".webp" }
                        .Select(ext => Path.Combine(grid, $"{appId}{suffix}{ext}"))
                        .FirstOrDefault(File.Exists);
                    var lastPlayed = entry.GetLong("LastPlayTime");
                    result.Add(new GameMetadata
                    {
                        GameId = GetShortcutGameId(appId),
                        Name = name.Trim(),
                        InstallDirectory = startDir,
                        IsInstalled = true,
                        Source = new MetadataNameProperty("Steam"),
                        Platforms = new HashSet<MetadataProperty>
                        {
                            new MetadataSpecProperty(Linux.WindowsCompat.IsWindowsProgram(exe) ? "pc_windows" : "pc_linux")
                        },
                        LastActivity = lastPlayed > 0 ? DateTimeOffset.FromUnixTimeSeconds(lastPlayed).LocalDateTime : null,
                        CoverImage = FileOrNull(art("p") ?? FindLutrisCover(name)),
                        BackgroundImage = FileOrNull(art("_hero")),
                        Icon = FileOrNull(Unquote(entry.GetString("icon")))
                    });
                }
            }
            catch (Exception e)
            {
                logger.Error(e, $"Failed to read Steam shortcuts {path}");
            }

            return result;
        }

        /// <summary>
        /// Lutris's cover for a game of the same name. People often manage Steam
        /// shortcuts through Lutris, which downloads covers Steam doesn't have.
        /// </summary>
        public static string FindLutrisCover(string name)
        {
            var slug = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
            if (slug.IsNullOrEmpty())
            {
                return null;
            }

            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return new[] { ".local/share/lutris/coverart", ".var/app/net.lutris.Lutris/data/lutris/coverart" }
                .Select(dir => Path.Combine(home, dir, slug + ".jpg"))
                .FirstOrDefault(File.Exists);
        }

        /// <summary>
        /// True when the install folder has a Linux binary near the top. Used when
        /// there's no Proton prefix yet, e.g. a game installed but never started.
        /// </summary>
        public static bool HasNativeBinary(string dir)
        {
            var nativeExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "", ".x86_64", ".x86", ".bin", ".elf" };
            try
            {
                var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true };
                return Directory.EnumerateFiles(dir, "*", options)
                    .Take(5000)
                    .Where(a => nativeExtensions.Contains(Path.GetExtension(a)))
                    .Any(Linux.LinuxExecutables.IsNativeExecutable);
            }
            catch
            {
                return false;
            }
        }

        private GameMetadata ReadManifest(string manifestPath, string steamapps, Dictionary<string, (ulong playtime, DateTime? lastPlayed)> stats)
        {
            VdfNode state;
            try
            {
                state = VdfNode.ParseFile(manifestPath).Get("AppState");
            }
            catch (Exception e)
            {
                logger.Warn(e, $"Skipping unreadable Steam manifest {manifestPath}");
                return null;
            }

            var appId = state?.GetString("appid");
            var name = state?.GetString("name");
            var installDir = state?.GetString("installdir");
            if (appId.IsNullOrEmpty() || installDir.IsNullOrEmpty() || IsTool(appId, name))
            {
                return null;
            }

            // StateFlags bit 4: fully installed (other bits: update queued, running...).
            if ((state.GetLong("StateFlags") & 4) == 0)
            {
                return null;
            }

            var fullInstallDir = Path.Combine(steamapps, "common", installDir);
            var usesProton = Directory.Exists(Path.Combine(steamapps, "compatdata", appId)) ||
                             Directory.Exists(Path.Combine(Root, "steamapps", "compatdata", appId)) ||
                             !HasNativeBinary(fullInstallDir);
            var game = new GameMetadata
            {
                GameId = appId,
                Name = name.IsNullOrEmpty() ? $"Steam app {appId}" : name.Trim(),
                InstallDirectory = fullInstallDir,
                IsInstalled = true,
                Source = new MetadataNameProperty("Steam"),
                Platforms = new HashSet<MetadataProperty> { new MetadataSpecProperty(usesProton ? "pc_windows" : "pc_linux") },
                Links = new List<Link> { new Link("Store", $"https://store.steampowered.com/app/{appId}") },
                InstallSize = (ulong)Math.Max(0, state.GetLong("SizeOnDisk")),
                // Newer clients name the portrait cover library_capsule.jpg.
                CoverImage = FileOrNull(FindCachedImage(appId, "library_600x900.jpg") ?? FindCachedImage(appId, "library_capsule.jpg")),
                BackgroundImage = FileOrNull(FindCachedImage(appId, "library_hero.jpg")),
                Icon = FileOrNull(FindIcon(appId))
            };

            if (stats.TryGetValue(appId, out var stat))
            {
                game.Playtime = stat.playtime;
                game.LastActivity = stat.lastPlayed;
            }

            return game;
        }

        /// <summary>
        /// The game's small icon: "{appid}_icon.jpg" in the old cache layout; in the new one,
        /// a file named by its 40-digit hash in the game's folder (Steam's "clienticon").
        /// </summary>
        public string FindIcon(string appId)
        {
            if (Root == null)
            {
                return null;
            }

            var cache = Path.Combine(Root, "appcache", "librarycache");
            var flat = Path.Combine(cache, $"{appId}_icon.jpg");
            if (File.Exists(flat))
            {
                return flat;
            }

            var appDir = Path.Combine(cache, appId);
            try
            {
                return Directory.Exists(appDir)
                    ? Directory.EnumerateFiles(appDir, "*.jpg", SearchOption.AllDirectories)
                        .FirstOrDefault(a => Regex.IsMatch(Path.GetFileNameWithoutExtension(a), "^[0-9a-f]{40}$"))
                    : null;
            }
            catch (IOException)
            {
                return null;
            }
        }

        /// <summary>Artwork the Steam client has already downloaded.</summary>
        public string FindCachedImage(string appId, string fileName)
        {
            var cache = Path.Combine(Root, "appcache", "librarycache");
            var flat = Path.Combine(cache, $"{appId}_{fileName}"); // pre-2024 layout
            if (File.Exists(flat))
            {
                return flat;
            }

            var appDir = Path.Combine(cache, appId);
            if (!Directory.Exists(appDir))
            {
                return null;
            }

            var direct = Path.Combine(appDir, fileName);
            if (File.Exists(direct))
            {
                return direct;
            }

            // Newer clients sometimes keep artwork in a hash-named subfolder.
            try
            {
                return Directory.EnumerateFiles(appDir, fileName, SearchOption.AllDirectories).FirstOrDefault();
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Play time (seconds) and last played, from the most recently used account.</summary>
        private Dictionary<string, (ulong, DateTime?)> ReadUserStats()
        {
            var result = new Dictionary<string, (ulong, DateTime?)>();
            try
            {
                var configDir = GetActiveUserConfigDir();
                var config = configDir == null ? null : Path.Combine(configDir.FullName, "localconfig.vdf");
                if (config == null || !File.Exists(config))
                {
                    return result;
                }

                var apps = VdfNode.ParseFile(config).Get("UserLocalConfigStore", "Software", "Valve", "Steam", "apps");
                foreach (var app in apps?.Children ?? new Dictionary<string, VdfNode>())
                {
                    var minutes = app.Value.GetLong("Playtime");
                    var last = app.Value.GetLong("LastPlayed");
                    result[app.Key] = (
                        (ulong)Math.Max(0, minutes) * 60,
                        last > 0 ? DateTimeOffset.FromUnixTimeSeconds(last).LocalDateTime : null);
                }
            }
            catch (Exception e)
            {
                logger.Warn(e, "Failed to read Steam play time.");
            }

            return result;
        }

        public override AutomaticPlayController GetPlayController(Game game)
        {
            return new AutomaticPlayController(game)
            {
                Name = "Play",
                Type = AutomaticPlayActionType.Url,
                Path = $"steam://rungameid/{game.GameId}",
                // Game processes (native or under Proton) run from the install folder;
                // Steam itself does not, so tracking ends when the game does.
                TrackingMode = TrackingMode.Directory,
                TrackingPath = game.InstallDirectory
            };
        }
    }
}
