using Playnite.Common;
using Microsoft.Data.Sqlite;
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
    /// <summary>
    /// Games from Lutris (native or Flatpak), read from its pga.db without modifying it,
    /// and started through Lutris so its runners, Wine versions and per-game settings
    /// apply. Besides installed games this lists games owned on the stores connected in
    /// Lutris (GOG, Epic, EA app, Ubisoft Connect, Battle.net, Amazon, itch.io, Humble),
    /// which install through Lutris. Steam games are skipped, as SteamLibrary imports those.
    /// </summary>
    public class LutrisLibrary : LocalLibraryPlugin
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        public static readonly Guid PluginId = Guid.Parse("4A7C2B8E-5D1F-4E63-9B0A-7F2C61D8E3B5");
        private const string flatpakId = "net.lutris.Lutris";

        private readonly (string dataDir, bool flatpak)[] candidates;
        private (string dataDir, bool flatpak)? found;
        private bool searched;

        public override Guid Id => PluginId;
        public override string Name => "Lutris";

        public LutrisLibrary() : this(null)
        {
        }

        /// <param name="dataDir">Lutris data folder (the one holding pga.db); null to find it.</param>
        public LutrisLibrary(string dataDir)
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var xdgData = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            candidates = dataDir != null
                ? new[] { (dataDir, false) }
                : new[]
                {
                    (Path.Combine(xdgData.IsNullOrEmpty() ? Path.Combine(home, ".local/share") : xdgData, "lutris"), false),
                    (Path.Combine(home, ".var/app", flatpakId, "data/lutris"), true)
                };
        }

        private (string dataDir, bool flatpak)? Location
        {
            get
            {
                if (!searched)
                {
                    searched = true;
                    found = candidates.Where(a => File.Exists(Path.Combine(a.dataDir, "pga.db"))).Select(a => ((string, bool)?)a).FirstOrDefault();
                }

                return found;
            }
        }

        public override bool IsAvailable => Location != null;

        /// <summary>Lutris service ids whose owned games another library already lists (e.g. Heroic's Epic).</summary>
        public Func<IEnumerable<string>> SkipOwnedServices { get; set; } = () => Enumerable.Empty<string>();

        /// <summary>Store names for Lutris service ids.</summary>
        public static readonly IReadOnlyDictionary<string, string> ServiceNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["gog"] = "GOG",
            ["egs"] = "Epic",
            ["ea_app"] = "EA app",
            ["origin"] = "EA app",
            ["ubisoft"] = "Ubisoft Connect",
            ["battlenet"] = "Battle.net",
            ["amazon"] = "Amazon",
            ["itchio"] = "itch.io",
            ["humblebundle"] = "Humble",
            ["steam"] = "Steam",
        };

        public static string ServiceName(string service) =>
            service.IsNullOrEmpty() ? "Lutris" : ServiceNames.TryGetValue(service, out var name) ? name : service;

        /// <summary>Game id of a store game: "service:appid", stable whether or not it is installed.</summary>
        public static string ServiceGameId(string service, string appId) => $"{service}:{appId}";

        private SqliteConnection Open()
        {
            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(Location.Value.dataDir, "pga.db"),
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            };
            var connection = new SqliteConnection(builder.ToString());
            connection.Open();
            return connection;
        }

        private static HashSet<string> Columns(SqliteConnection connection, string table)
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"PRAGMA table_info({table})";
            using var reader = command.ExecuteReader();
            var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (reader.Read())
            {
                columns.Add(reader.GetString(1));
            }

            return columns;
        }

        protected override IEnumerable<GameMetadata> Scan(CancellationToken cancelToken)
        {
            var (dataDir, _) = Location.Value;
            var games = new List<GameMetadata>();
            var installedServiceGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            using (var connection = Open())
            {
                var hasService = Columns(connection, "games").Contains("service_id");
                using var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT id, name, slug, runner, platform, directory, playtime, lastplayed, configpath, " +
                    (hasService ? "service, service_id " : "NULL, NULL ") +
                    "FROM games WHERE installed = 1 AND COALESCE(runner, '') NOT IN ('', 'steam')";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    cancelToken.ThrowIfCancellationRequested();
                    string text(int i) => reader.IsDBNull(i) ? null : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture);
                    var id = text(0);
                    var slug = text(2);
                    var directory = text(5);
                    var (exe, args) = ReadGameConfig(dataDir, text(8));
                    if (IsSteamLauncher(exe, args))
                    {
                        // A Steam shortcut wrapped in Lutris: SteamLibrary imports it
                        // with its real folder, so tracking works.
                        continue;
                    }

                    if (directory.IsNullOrEmpty() && !exe.IsNullOrEmpty() && exe.StartsWith("/") &&
                        !exe.StartsWith("/usr/") && File.Exists(exe))
                    {
                        directory = Path.GetDirectoryName(exe);
                    }

                    var hours = reader.IsDBNull(6) ? 0 : Convert.ToDouble(reader.GetValue(6), System.Globalization.CultureInfo.InvariantCulture);
                    var lastPlayed = reader.IsDBNull(7) ? 0 : Convert.ToInt64(reader.GetValue(7));
                    var service = text(9);
                    var serviceId = text(10);
                    var isStoreGame = !service.IsNullOrEmpty() && !serviceId.IsNullOrEmpty() && service != "steam";
                    if (isStoreGame)
                    {
                        installedServiceGames.Add(ServiceGameId(service, serviceId));
                    }

                    games.Add(new GameMetadata
                    {
                        // Store games keep one id whether installed or only owned.
                        GameId = isStoreGame ? ServiceGameId(service, serviceId) : id,
                        Name = text(1) ?? slug,
                        InstallDirectory = directory.IsNullOrEmpty() ? null : directory,
                        IsInstalled = true,
                        Source = new MetadataNameProperty(ServiceName(isStoreGame ? service : null)),
                        Platforms = MapPlatform(text(4), text(3)),
                        Playtime = (ulong)Math.Max(0, Math.Round(hours * 3600)),
                        LastActivity = lastPlayed > 0 ? DateTimeOffset.FromUnixTimeSeconds(lastPlayed).LocalDateTime : null,
                        Links = slug.IsNullOrEmpty() ? null : new List<Link> { new Link("Lutris", $"https://lutris.net/games/{slug}/") },
                        CoverImage = slug.IsNullOrEmpty() ? null : FileOrNull(Path.Combine(dataDir, "coverart", $"{slug}.jpg"))
                    });
                }

                games.AddRange(ReadOwnedGames(connection, dataDir, installedServiceGames, cancelToken));
            }

            return games;
        }

        /// <summary>Games owned on stores connected in Lutris that aren't installed.</summary>
        private IEnumerable<GameMetadata> ReadOwnedGames(SqliteConnection connection, string dataDir, HashSet<string> installed, CancellationToken cancelToken)
        {
            var columns = Columns(connection, "service_games");
            if (!columns.Contains("service") || !columns.Contains("appid"))
            {
                yield break;
            }

            var skip = new HashSet<string>(SkipOwnedServices() ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase) { "steam" };
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT service, appid, name, slug, " + (columns.Contains("lutris_slug") ? "lutris_slug " : "NULL ") +
                                  "FROM service_games";
            using var reader = command.ExecuteReader();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (reader.Read())
            {
                cancelToken.ThrowIfCancellationRequested();
                string text(int i) => reader.IsDBNull(i) ? null : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture);
                var service = text(0);
                var appId = text(1);
                var name = text(2);
                if (service.IsNullOrEmpty() || appId.IsNullOrEmpty() || name.IsNullOrWhiteSpace() || skip.Contains(service))
                {
                    continue;
                }

                var gameId = ServiceGameId(service, appId);
                if (installed.Contains(gameId) || !seen.Add(gameId))
                {
                    continue;
                }

                var slug = text(4) ?? text(3);
                yield return new GameMetadata
                {
                    GameId = gameId,
                    Name = name,
                    IsInstalled = false,
                    Source = new MetadataNameProperty(ServiceName(service)),
                    Links = text(4).IsNullOrEmpty() ? null : new List<Link> { new Link("Lutris", $"https://lutris.net/games/{text(4)}/") },
                    CoverImage = slug.IsNullOrEmpty() ? null : FileOrNull(Path.Combine(dataDir, "coverart", $"{slug}.jpg"))
                };
            }
        }

        private static bool TryParseServiceGameId(string gameId, out string service, out string appId)
        {
            var separator = gameId?.IndexOf(':') ?? -1;
            service = separator > 0 ? gameId[..separator] : null;
            appId = separator > 0 ? gameId[(separator + 1)..] : null;
            return separator > 0;
        }

        /// <summary>Lutris's own id for a game; store games are looked up by their store id.</summary>
        private string FindLutrisId(Game game, bool installedOnly)
        {
            if (!TryParseServiceGameId(game.GameId, out var service, out var appId))
            {
                return game.GameId;
            }

            if (Location == null)
            {
                return null;
            }

            using var connection = Open();
            if (!Columns(connection, "games").Contains("service_id"))
            {
                return null;
            }

            using var command = connection.CreateCommand();
            command.CommandText = "SELECT id FROM games WHERE service = $service AND service_id = $appId" +
                                  (installedOnly ? " AND installed = 1" : string.Empty) + " ORDER BY installed DESC LIMIT 1";
            command.Parameters.AddWithValue("$service", service);
            command.Parameters.AddWithValue("$appId", appId);
            return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
        }

        private void StartLutris(string uri)
        {
            if (Location?.flatpak == true)
            {
                ProcessStarter.StartProcess("flatpak", $"run {flatpakId} {uri}");
            }
            else
            {
                ProcessStarter.StartProcess("lutris", uri);
            }
        }

        public override bool CanOpenClient => IsAvailable;

        public override void OpenClient() => StartLutris(string.Empty);

        /// <summary>Owned store games install through Lutris's install page for the game.</summary>
        public override bool CanInstall(Game game) => !game.IsInstalled && TryParseServiceGameId(game.GameId, out _, out _) && IsAvailable;

        public override void Install(Game game)
        {
            // "lutris:<game slug>" opens Lutris's installer choice for the game, the store's included.
            var slug = FindSlug(game);
            StartLutris(slug.IsNullOrEmpty() ? string.Empty : $"lutris:{slug}");
        }

        public override bool? IsGameInstalled(Game game)
        {
            try
            {
                return !FindLutrisId(game, installedOnly: true).IsNullOrEmpty();
            }
            catch (Exception e)
            {
                logger.Warn(e, "Failed to read the Lutris database.");
                return null;
            }
        }

        private string FindSlug(Game game)
        {
            if (!TryParseServiceGameId(game.GameId, out var service, out var appId) || Location == null)
            {
                return null;
            }

            using var connection = Open();
            var columns = Columns(connection, "service_games");
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT {(columns.Contains("lutris_slug") ? "COALESCE(lutris_slug, slug)" : "slug")} FROM service_games " +
                                  "WHERE service = $service AND appid = $appId LIMIT 1";
            command.Parameters.AddWithValue("$service", service);
            command.Parameters.AddWithValue("$appId", appId);
            return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
        }

        public static bool IsSteamLauncher(string exe, string args)
        {
            return !exe.IsNullOrEmpty() && Path.GetFileName(exe) == "steam" &&
                   args?.TrimStart().StartsWith("steam://", StringComparison.OrdinalIgnoreCase) == true;
        }

        /// <summary>game.exe and game.args from games/{configpath}.yml, if present.</summary>
        private static (string exe, string args) ReadGameConfig(string dataDir, string configPath)
        {
            if (configPath.IsNullOrEmpty())
            {
                return (null, null);
            }

            // Older Lutris kept these in ~/.config/lutris/games.
            var candidates = new[]
            {
                Path.Combine(dataDir, "games", configPath + ".yml"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config/lutris/games", configPath + ".yml")
            };
            var file = candidates.FirstOrDefault(File.Exists);
            if (file == null)
            {
                return (null, null);
            }

            try
            {
                var yaml = new YamlDotNet.RepresentationModel.YamlStream();
                using (var reader = new StreamReader(file))
                {
                    yaml.Load(reader);
                }

                if (yaml.Documents.FirstOrDefault()?.RootNode is YamlDotNet.RepresentationModel.YamlMappingNode root &&
                    root.Children.TryGetValue(new YamlDotNet.RepresentationModel.YamlScalarNode("game"), out var gameNode) &&
                    gameNode is YamlDotNet.RepresentationModel.YamlMappingNode game)
                {
                    string scalar(string key) => game.Children.TryGetValue(new YamlDotNet.RepresentationModel.YamlScalarNode(key), out var value)
                        ? (value as YamlDotNet.RepresentationModel.YamlScalarNode)?.Value
                        : null;
                    return (scalar("exe"), scalar("args"));
                }
            }
            catch (Exception e)
            {
                logger.Warn(e, $"Failed to read Lutris game config {file}");
            }

            return (null, null);
        }

        private static HashSet<MetadataProperty> MapPlatform(string platform, string runner)
        {
            if (platform.IsNullOrEmpty())
            {
                platform = runner == "linux" ? "Linux" : runner == "wine" ? "Windows" : null;
            }

            return platform switch
            {
                null => null,
                "Linux" => new HashSet<MetadataProperty> { new MetadataSpecProperty("pc_linux") },
                "Windows" => new HashSet<MetadataProperty> { new MetadataSpecProperty("pc_windows") },
                "MS-DOS" => new HashSet<MetadataProperty> { new MetadataSpecProperty("pc_dos") },
                _ => new HashSet<MetadataProperty> { new MetadataNameProperty(platform) }
            };
        }

        public override AutomaticPlayController GetPlayController(Game game)
        {
            var flatpak = Location?.flatpak == true;
            var uri = $"lutris:rungameid/{FindLutrisId(game, installedOnly: true) ?? game.GameId}";
            var trackDir = !game.InstallDirectory.IsNullOrEmpty() && Directory.Exists(game.InstallDirectory);
            return new AutomaticPlayController(game)
            {
                Name = "Play",
                Type = AutomaticPlayActionType.File,
                Path = flatpak ? "flatpak" : "lutris",
                Arguments = flatpak ? $"run {flatpakId} {uri}" : uri,
                // Lutris keeps running while the game does when started this way,
                // so its process tree is a fallback when there's no install folder.
                TrackingMode = trackDir ? TrackingMode.Directory : TrackingMode.Process,
                TrackingPath = trackDir ? game.InstallDirectory : null
            };
        }
    }
}
