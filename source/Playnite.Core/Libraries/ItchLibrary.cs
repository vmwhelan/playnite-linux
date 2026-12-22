using Microsoft.Data.Sqlite;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace Playnite.Libraries
{
    /// <summary>
    /// Games from the itch.io app (native or Flatpak), read (read-only) from butler's
    /// database: installed games ("caves") and games you own (download keys). Games start
    /// through the app (itch://caves/…/launch). Uses upstream Playnite's itch.io library and
    /// game ids, so a library brought over from Windows matches up.
    /// </summary>
    public class ItchLibrary : LocalLibraryPlugin
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        public static readonly Guid PluginId = Guid.Parse("00000001-EBB2-4EEC-ABCB-7C89937A42BB");

        private readonly string[] candidates;
        private string dbPath;
        private bool searched;

        public override Guid Id => PluginId;
        public override string Name => "itch.io";
        public override string Launcher => "The itch.io app";

        public ItchLibrary() : this(null)
        {
        }

        /// <param name="dbPath">Path of butler.db; null to find it.</param>
        public ItchLibrary(string dbPath)
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var xdgConfig = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            candidates = dbPath != null
                ? new[] { dbPath }
                : new[]
                {
                    Path.Combine(xdgConfig.IsNullOrEmpty() ? Path.Combine(home, ".config") : xdgConfig, "itch", "db", "butler.db"),
                    Path.Combine(home, ".var/app/io.itch.itch/config/itch/db/butler.db")
                };
        }

        private string DbPath
        {
            get
            {
                if (!searched)
                {
                    searched = true;
                    dbPath = candidates.FirstOrDefault(File.Exists);
                }

                return dbPath;
            }
        }

        public override bool IsAvailable => DbPath != null;

        private SqliteConnection Open()
        {
            var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = DbPath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString());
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

        private class Cave
        {
            public string CaveId;
            public string Path;
            public ulong SecondsRun;
            public DateTime? LastTouched;
        }

        private Dictionary<string, Cave> ReadCaves(SqliteConnection connection)
        {
            var caves = new Dictionary<string, Cave>();
            var columns = Columns(connection, "caves");
            if (!columns.Contains("game_id"))
            {
                return caves;
            }

            var hasLocations = Columns(connection, "install_locations").Contains("path");
            using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT c.id, c.game_id, " +
                (columns.Contains("install_folder_name") ? "c.install_folder_name, " : "NULL, ") +
                (hasLocations && columns.Contains("install_location_id") ? "l.path, " : "NULL, ") +
                (columns.Contains("seconds_run") ? "c.seconds_run, " : "0, ") +
                (columns.Contains("last_touched_at") ? "c.last_touched_at " : "NULL ") +
                "FROM caves c" + (hasLocations && columns.Contains("install_location_id") ? " LEFT JOIN install_locations l ON l.id = c.install_location_id" : string.Empty);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                string text(int i) => reader.IsDBNull(i) ? null : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture);
                var gameId = text(1);
                if (gameId.IsNullOrEmpty() || caves.ContainsKey(gameId))
                {
                    continue;
                }

                var folder = text(2);
                var location = text(3);
                caves[gameId] = new Cave
                {
                    CaveId = text(0),
                    Path = !folder.IsNullOrEmpty() && !location.IsNullOrEmpty() ? System.IO.Path.Combine(location, folder) : null,
                    SecondsRun = reader.IsDBNull(4) ? 0 : (ulong)Math.Max(0, Convert.ToInt64(reader.GetValue(4), CultureInfo.InvariantCulture)),
                    LastTouched = DateTime.TryParse(text(5), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var touched) ? touched.ToLocalTime() : null
                };
            }

            return caves;
        }

        protected override IEnumerable<GameMetadata> Scan(CancellationToken cancelToken)
        {
            var games = new List<GameMetadata>();
            using var connection = Open();
            var caves = ReadCaves(connection);
            var gameColumns = Columns(connection, "games");
            if (!gameColumns.Contains("title"))
            {
                return games;
            }

            var owned = new HashSet<string>(caves.Keys);
            if (Columns(connection, "download_keys").Contains("game_id"))
            {
                using var keys = connection.CreateCommand();
                keys.CommandText = "SELECT DISTINCT game_id FROM download_keys";
                using var reader = keys.ExecuteReader();
                while (reader.Read())
                {
                    if (!reader.IsDBNull(0))
                    {
                        owned.Add(Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture));
                    }
                }
            }

            using var command = connection.CreateCommand();
            command.CommandText = "SELECT id, title, " + (gameColumns.Contains("classification") ? "classification, " : "NULL, ") +
                                  (gameColumns.Contains("url") ? "url " : "NULL ") + "FROM games";
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    cancelToken.ThrowIfCancellationRequested();
                    string text(int i) => reader.IsDBNull(i) ? null : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture);
                    var id = text(0);
                    var classification = text(2);
                    // Only games (not tools, soundtracks, comics...) that are owned or installed.
                    if (id.IsNullOrEmpty() || !owned.Contains(id) || (classification != null && classification != "game"))
                    {
                        continue;
                    }

                    caves.TryGetValue(id, out var cave);
                    games.Add(new GameMetadata
                    {
                        GameId = id,
                        Name = text(1)?.Trim() ?? id,
                        IsInstalled = cave?.Path != null,
                        InstallDirectory = cave?.Path,
                        Source = new MetadataNameProperty("itch.io"),
                        Playtime = cave?.SecondsRun ?? 0,
                        LastActivity = cave?.LastTouched,
                        Links = text(3).IsNullOrEmpty() ? null : new List<Link> { new Link("itch.io", text(3)) }
                    });
                }
            }

            return games;
        }

        private string FindCaveId(Game game)
        {
            if (DbPath == null)
            {
                return null;
            }

            try
            {
                using var connection = Open();
                return ReadCaves(connection).TryGetValue(game.GameId, out var cave) ? cave.CaveId : null;
            }
            catch (Exception e)
            {
                logger.Warn(e, "Failed to read the itch.io database.");
                return null;
            }
        }

        public override bool? IsGameInstalled(Game game) => DbPath == null ? null : FindCaveId(game) != null;

        /// <summary>The itch app opens the game's page, where it can be installed.</summary>
        public override bool CanInstall(Game game) => !game.IsInstalled && IsAvailable;

        public override void Install(Game game) => Playnite.Common.ProcessStarter.StartUrl($"itch://games/{game.GameId}");

        public override bool CanOpenClient => IsAvailable;

        public override void OpenClient() => Playnite.Common.ProcessStarter.StartUrl("itch://library");

        public override AutomaticPlayController GetPlayController(Game game)
        {
            var caveId = FindCaveId(game);
            var trackDir = !game.InstallDirectory.IsNullOrEmpty() && Directory.Exists(game.InstallDirectory);
            return new AutomaticPlayController(game)
            {
                Name = "Play",
                Type = AutomaticPlayActionType.Url,
                Path = caveId != null ? $"itch://caves/{caveId}/launch" : $"itch://games/{game.GameId}",
                TrackingMode = trackDir ? TrackingMode.Directory : TrackingMode.Default,
                TrackingPath = trackDir ? game.InstallDirectory : null
            };
        }
    }
}
