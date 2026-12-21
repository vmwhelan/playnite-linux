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
    /// Installed games from Lutris (native or Flatpak), read from its pga.db
    /// without modifying it, and started through Lutris so its runners, Wine
    /// versions and per-game settings apply. Lutris entries for Steam games are
    /// skipped, as SteamLibrary imports those.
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

        protected override IEnumerable<GameMetadata> Scan(CancellationToken cancelToken)
        {
            var (dataDir, _) = Location.Value;
            var games = new List<GameMetadata>();
            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(dataDir, "pga.db"),
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            };

            using (var connection = new SqliteConnection(builder.ToString()))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT id, name, slug, runner, platform, directory, playtime, lastplayed, configpath " +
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
                    games.Add(new GameMetadata
                    {
                        GameId = id,
                        Name = text(1) ?? slug,
                        InstallDirectory = directory.IsNullOrEmpty() ? null : directory,
                        IsInstalled = true,
                        Source = new MetadataNameProperty("Lutris"),
                        Platforms = MapPlatform(text(4), text(3)),
                        Playtime = (ulong)Math.Max(0, Math.Round(hours * 3600)),
                        LastActivity = lastPlayed > 0 ? DateTimeOffset.FromUnixTimeSeconds(lastPlayed).LocalDateTime : null,
                        Links = slug.IsNullOrEmpty() ? null : new List<Link> { new Link("Lutris", $"https://lutris.net/games/{slug}/") },
                        CoverImage = slug.IsNullOrEmpty() ? null : FileOrNull(Path.Combine(dataDir, "coverart", $"{slug}.jpg"))
                    });
                }
            }

            return games;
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
            var uri = $"lutris:rungameid/{game.GameId}";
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
