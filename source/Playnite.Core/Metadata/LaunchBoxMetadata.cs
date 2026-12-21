using Microsoft.Data.Sqlite;
using Playnite.Common;
using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace Playnite.Metadata
{
    /// <summary>
    /// Metadata from the LaunchBox Games Database, like the popular LaunchBox metadata add-on for
    /// upstream Playnite. LaunchBox publishes the whole database as one archive (Metadata.zip,
    /// no account needed); it is downloaded on request and kept as a local SQLite index, so
    /// looking games up needs no network. Only images are downloaded per game. Good for
    /// emulated games: matching uses the game's platform.
    /// </summary>
    public class LaunchBoxMetadata : IMetadataSource
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        public const string ArchiveUrl = "https://gamesdb.launchbox-app.com/Metadata.zip";
        public const string ImageUrl = "https://images.launchbox-app.com/";
        public const string GameUrl = "https://gamesdb.launchbox-app.com/games/details/";

        public string Id => "launchbox";
        public string Name => "LaunchBox";
        public bool IsReady => File.Exists(DatabasePath);

        /// <summary>The local index (built by <see cref="BuildDatabase"/>).</summary>
        public string DatabasePath { get; }

        private readonly Playnite.Database.GameDatabase library;

        /// <param name="library">The game library, to read games' platforms.</param>
        public LaunchBoxMetadata(string databasePath, Playnite.Database.GameDatabase library = null)
        {
            DatabasePath = databasePath;
            this.library = library;
        }

        public DateTime? DatabaseDate => IsReady ? File.GetLastWriteTime(DatabasePath) : null;

        /// <summary>Downloads Metadata.zip and rebuilds the index. Reports (stage, fraction 0–1).</summary>
        public async Task DownloadDatabase(IProgress<(string Stage, double Fraction)> progress, CancellationToken cancelToken)
        {
            var temp = DatabasePath + ".zip.part";
            Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath));
            try
            {
                using (var response = await MetadataUpdater.SharedClient.GetAsync(ArchiveUrl, System.Net.Http.HttpCompletionOption.ResponseHeadersRead, cancelToken))
                {
                    response.EnsureSuccessStatusCode();
                    var total = response.Content.Headers.ContentLength ?? 0;
                    await using var input = await response.Content.ReadAsStreamAsync(cancelToken);
                    await using var output = File.Create(temp);
                    var buffer = new byte[1 << 16];
                    long done = 0;
                    int read;
                    while ((read = await input.ReadAsync(buffer, cancelToken)) > 0)
                    {
                        await output.WriteAsync(buffer.AsMemory(0, read), cancelToken);
                        done += read;
                        progress?.Report(("Downloading", total > 0 ? done / (double)total : 0));
                    }
                }

                await Task.Run(() => BuildDatabase(temp, progress, cancelToken), cancelToken);
            }
            finally
            {
                FileSystem.DeleteFile(temp);
            }
        }

        /// <summary>Builds the local index from a LaunchBox Metadata.zip (or Metadata.xml).</summary>
        public void BuildDatabase(string archivePath, IProgress<(string Stage, double Fraction)> progress = null, CancellationToken cancelToken = default)
        {
            var building = DatabasePath + ".building";
            FileSystem.DeleteFile(building);
            using (var archive = archivePath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ? null : ZipFile.OpenRead(archivePath))
            {
                var entry = archive?.Entries.FirstOrDefault(a => a.FullName.Equals("Metadata.xml", StringComparison.OrdinalIgnoreCase));
                if (archive != null && entry == null)
                {
                    throw new InvalidDataException("Metadata.xml is missing from the LaunchBox archive.");
                }

                var length = entry?.Length ?? new FileInfo(archivePath).Length;
                using var stream = entry != null ? entry.Open() : File.OpenRead(archivePath);
                using var counting = new CountingStream(stream);
                using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = building, Pooling = false }.ToString());
                connection.Open();
                Execute(connection, @"
                    PRAGMA journal_mode = OFF; PRAGMA synchronous = OFF;
                    CREATE TABLE games (id INTEGER PRIMARY KEY, name TEXT, norm TEXT, platform TEXT, overview TEXT, release_date TEXT,
                        release_year INTEGER, developer TEXT, publisher TEXT, genres TEXT, rating REAL, rating_count INTEGER,
                        wikipedia TEXT, video TEXT, esrb TEXT, max_players INTEGER, cooperative INTEGER);
                    CREATE TABLE names (id INTEGER, norm TEXT);
                    CREATE TABLE images (id INTEGER, file TEXT, type TEXT, region TEXT);");

                using var transaction = connection.BeginTransaction();
                var insertGame = Command(connection, transaction,
                    "INSERT OR REPLACE INTO games VALUES ($id,$name,$norm,$platform,$overview,$release_date,$release_year,$developer,$publisher,$genres,$rating,$rating_count,$wikipedia,$video,$esrb,$max_players,$cooperative)");
                var insertName = Command(connection, transaction, "INSERT INTO names VALUES ($id,$norm)");
                var insertImage = Command(connection, transaction, "INSERT INTO images VALUES ($id,$file,$type,$region)");

                using var reader = XmlReader.Create(counting, new XmlReaderSettings { IgnoreWhitespace = true, IgnoreComments = true, DtdProcessing = DtdProcessing.Ignore });
                var count = 0;
                reader.MoveToContent();
                while (!reader.EOF)
                {
                    if (reader.NodeType != XmlNodeType.Element || reader.Depth != 1)
                    {
                        reader.Read();
                        continue;
                    }

                    var kind = reader.Name;
                    if (kind is not ("Game" or "GameAlternateName" or "GameImage"))
                    {
                        reader.Skip();
                        continue;
                    }

                    // Reading the element moves the reader to the next sibling.
                    var element = (System.Xml.Linq.XElement)System.Xml.Linq.XNode.ReadFrom(reader);
                    var values = new Dictionary<string, string>();
                    foreach (var field in element.Elements())
                    {
                        values[field.Name.LocalName] = field.Value;
                    }
                    if (!long.TryParse(Get(values, "DatabaseID"), out var id))
                    {
                        continue;
                    }

                    switch (kind)
                    {
                        case "Game":
                            Run(insertGame, ("$id", id), ("$name", Get(values, "Name")), ("$norm", SteamStoreMetadata.NormalizeName(Get(values, "Name"))),
                                ("$platform", Get(values, "Platform")), ("$overview", Get(values, "Overview")), ("$release_date", Get(values, "ReleaseDate")),
                                ("$release_year", Int(Get(values, "ReleaseYear"))), ("$developer", Get(values, "Developer")), ("$publisher", Get(values, "Publisher")),
                                ("$genres", Get(values, "Genres")), ("$rating", Double(Get(values, "CommunityRating"))), ("$rating_count", Int(Get(values, "CommunityRatingCount"))),
                                ("$wikipedia", Get(values, "WikipediaURL")), ("$video", Get(values, "VideoURL")), ("$esrb", Get(values, "ESRB")),
                                ("$max_players", Int(Get(values, "MaxPlayers"))), ("$cooperative", Get(values, "Cooperative") == "true" ? 1 : 0));
                            break;
                        case "GameAlternateName":
                            Run(insertName, ("$id", id), ("$norm", SteamStoreMetadata.NormalizeName(Get(values, "AlternateName"))));
                            break;
                        case "GameImage":
                            Run(insertImage, ("$id", id), ("$file", Get(values, "FileName")), ("$type", Get(values, "Type")), ("$region", Get(values, "Region")));
                            break;
                    }

                    if (++count % 5000 == 0)
                    {
                        cancelToken.ThrowIfCancellationRequested();
                        progress?.Report(("Indexing", length > 0 ? Math.Min(1, counting.Position / (double)length) : 0));
                    }
                }

                transaction.Commit();
                progress?.Report(("Indexing", 1));
                Execute(connection, "CREATE INDEX games_norm ON games(norm); CREATE INDEX names_norm ON names(norm); CREATE INDEX images_id ON images(id);");
            }

            SqliteConnection.ClearAllPools();
            File.Move(building, DatabasePath, true);
            logger.Info($"LaunchBox metadata index built: {DatabasePath}");
        }

        private static string Get(Dictionary<string, string> values, string key) =>
            values.TryGetValue(key, out var value) && !value.IsNullOrWhiteSpace() ? value.Trim() : null;

        private static object Int(string text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
        private static object Double(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

        private static void Execute(SqliteConnection connection, string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction transaction, string sql)
        {
            var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            return command;
        }

        private static void Run(SqliteCommand command, params (string Name, object Value)[] parameters)
        {
            command.Parameters.Clear();
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value ?? DBNull.Value);
            }

            command.ExecuteNonQuery();
        }

        private SqliteConnection OpenReadOnly()
        {
            var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = DatabasePath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString());
            connection.Open();
            return connection;
        }

        /// <summary>LaunchBox platform names for Playnite's platform ids.</summary>
        public static readonly IReadOnlyDictionary<string, string[]> PlatformNames = new Dictionary<string, string[]>
        {
            ["pc_windows"] = new[] { "Windows" },
            ["pc_linux"] = new[] { "Linux", "Windows" },
            ["pc_dos"] = new[] { "MS-DOS" },
            ["macintosh"] = new[] { "Apple Mac OS" },
            ["3do"] = new[] { "3DO Interactive Multiplayer" },
            ["amstrad_cpc"] = new[] { "Amstrad CPC" },
            ["apple_2"] = new[] { "Apple II" },
            ["arcade"] = new[] { "Arcade" },
            ["atari_2600"] = new[] { "Atari 2600" },
            ["atari_5200"] = new[] { "Atari 5200" },
            ["atari_7800"] = new[] { "Atari 7800" },
            ["atari_8bit"] = new[] { "Atari 800", "Atari XEGS" },
            ["atari_jaguar"] = new[] { "Atari Jaguar", "Atari Jaguar CD" },
            ["atari_lynx"] = new[] { "Atari Lynx" },
            ["atari_st"] = new[] { "Atari ST" },
            ["bandai_wonderswan"] = new[] { "WonderSwan" },
            ["bandai_wonderswan_color"] = new[] { "WonderSwan Color" },
            ["coleco_vision"] = new[] { "ColecoVision" },
            ["commodore_64"] = new[] { "Commodore 64" },
            ["commodore_amiga"] = new[] { "Commodore Amiga" },
            ["commodore_amiga_cd32"] = new[] { "Commodore Amiga CD32" },
            ["commodore_vci20"] = new[] { "Commodore VIC-20" },
            ["commodore_plus4"] = new[] { "Commodore Plus 4" },
            ["vectrex"] = new[] { "GCE Vectrex" },
            ["magnavox_odyssey_2"] = new[] { "Magnavox Odyssey 2" },
            ["mattel_intellivision"] = new[] { "Mattel Intellivision" },
            ["megaduck"] = new[] { "Mega Duck" },
            ["microsoft_msx"] = new[] { "Microsoft MSX" },
            ["microsoft_msx2"] = new[] { "Microsoft MSX2" },
            ["xbox"] = new[] { "Microsoft Xbox" },
            ["xbox360"] = new[] { "Microsoft Xbox 360" },
            ["xbox_one"] = new[] { "Microsoft Xbox One" },
            ["xbox_series"] = new[] { "Microsoft Xbox Series X/S" },
            ["nec_pc88"] = new[] { "NEC PC-8801" },
            ["nec_pc98"] = new[] { "NEC PC-9801" },
            ["nec_pcfx"] = new[] { "NEC PC-FX" },
            ["nec_supergrafx"] = new[] { "PC Engine SuperGrafx" },
            ["nec_turbografx_16"] = new[] { "NEC TurboGrafx-16" },
            ["nec_turbografx_cd"] = new[] { "NEC TurboGrafx-CD" },
            ["nintendo_3ds"] = new[] { "Nintendo 3DS" },
            ["nintendo_64"] = new[] { "Nintendo 64" },
            ["nintendo_ds"] = new[] { "Nintendo DS" },
            ["nintendo_dsi"] = new[] { "Nintendo DSi", "Nintendo DS" },
            ["nintendo_nes"] = new[] { "Nintendo Entertainment System" },
            ["nintendo_famicom_disk"] = new[] { "Nintendo Famicom Disk System" },
            ["nintendo_gameandwatch"] = new[] { "Nintendo Game & Watch" },
            ["nintendo_gameboy"] = new[] { "Nintendo Game Boy" },
            ["nintendo_gameboycolor"] = new[] { "Nintendo Game Boy Color" },
            ["nintendo_gameboyadvance"] = new[] { "Nintendo Game Boy Advance" },
            ["nintendo_gamecube"] = new[] { "Nintendo GameCube" },
            ["nintendo_super_nes"] = new[] { "Super Nintendo Entertainment System" },
            ["nintendo_switch"] = new[] { "Nintendo Switch" },
            ["nintendo_switch2"] = new[] { "Nintendo Switch 2" },
            ["nintendo_virtualboy"] = new[] { "Nintendo Virtual Boy" },
            ["nintendo_wii"] = new[] { "Nintendo Wii" },
            ["nintendo_wiiu"] = new[] { "Nintendo Wii U" },
            ["sega_32x"] = new[] { "Sega 32X" },
            ["sega_cd"] = new[] { "Sega CD" },
            ["sega_dreamcast"] = new[] { "Sega Dreamcast" },
            ["sega_gamegear"] = new[] { "Sega Game Gear" },
            ["sega_genesis"] = new[] { "Sega Genesis" },
            ["sega_mastersystem"] = new[] { "Sega Master System" },
            ["sega_saturn"] = new[] { "Sega Saturn" },
            ["sega_sg1000"] = new[] { "Sega SG-1000" },
            ["sharp_x1"] = new[] { "Sharp X1" },
            ["sharp_x68000"] = new[] { "Sharp X68000" },
            ["sinclair_zxspectrum"] = new[] { "Sinclair ZX Spectrum" },
            ["sinclair_zxspectrum3"] = new[] { "Sinclair ZX Spectrum" },
            ["sinclair_zx81"] = new[] { "Sinclair ZX-81" },
            ["snk_neogeo_aes"] = new[] { "SNK Neo Geo AES", "SNK Neo Geo MVS" },
            ["snk_neogeo_cd"] = new[] { "SNK Neo Geo CD" },
            ["snk_neogeopocket"] = new[] { "SNK Neo Geo Pocket" },
            ["snk_neogeopocket_color"] = new[] { "SNK Neo Geo Pocket Color" },
            ["sony_playstation"] = new[] { "Sony Playstation" },
            ["sony_playstation2"] = new[] { "Sony Playstation 2" },
            ["sony_playstation3"] = new[] { "Sony Playstation 3" },
            ["sony_playstation4"] = new[] { "Sony Playstation 4" },
            ["sony_playstation5"] = new[] { "Sony Playstation 5" },
            ["sony_psp"] = new[] { "Sony PSP" },
            ["sony_vita"] = new[] { "Sony Playstation Vita" },
            ["philips_cdi"] = new[] { "Philips CD-i" },
            ["pokemon_mini"] = new[] { "Nintendo Pokemon Mini" },
            ["watara_supervision"] = new[] { "Watara Supervision" },
            ["fairchild_channelf"] = new[] { "Fairchild Channel F" },
        };

        /// <summary>LaunchBox platform names a game can be on (none known: any platform, PC first).</summary>
        public static List<string> WantedPlatforms(IEnumerable<Platform> gamePlatforms)
        {
            var names = new List<string>();
            foreach (var platform in gamePlatforms ?? new List<Platform>())
            {
                if (platform == null)
                {
                    continue;
                }

                if (!platform.SpecificationId.IsNullOrEmpty() && PlatformNames.TryGetValue(platform.SpecificationId, out var mapped))
                {
                    names.AddRange(mapped);
                }

                names.Add(platform.Name);
            }

            return names.Where(a => !a.IsNullOrEmpty()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public FetchedMetadata Fetch(Game game, CancellationToken cancelToken)
        {
            if (!IsReady)
            {
                return null;
            }

            using var connection = OpenReadOnly();
            var best = FindBest(connection, game);
            return best == null ? null : Convert(best, LoadImages(connection, (long)best["id"]));
        }

        public string FindMatchId(Game game, CancellationToken cancelToken)
        {
            if (!IsReady)
            {
                return null;
            }

            using var connection = OpenReadOnly();
            return FindBest(connection, game)?["id"]?.ToString();
        }

        /// <summary>Games whose name (or another name) contains the words searched, best matches first.</summary>
        public List<MetadataSearchResult> Search(string query, CancellationToken cancelToken)
        {
            var norm = SteamStoreMetadata.NormalizeName(query);
            if (!IsReady || norm.IsNullOrEmpty())
            {
                return new List<MetadataSearchResult>();
            }

            using var connection = OpenReadOnly();
            using var command = connection.CreateCommand();
            command.CommandText = @"SELECT id, name, platform, release_year, developer, norm FROM games
                WHERE norm LIKE $like OR id IN (SELECT id FROM names WHERE norm LIKE $like)
                ORDER BY (norm = $n) DESC, (norm LIKE $prefix) DESC, rating_count DESC LIMIT 60";
            command.Parameters.AddWithValue("$n", norm);
            command.Parameters.AddWithValue("$like", "%" + norm.Replace(" ", "%") + "%");
            command.Parameters.AddWithValue("$prefix", norm + "%");
            var results = new List<MetadataSearchResult>();
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                results.Add(new MetadataSearchResult
                {
                    Id = reader.GetInt64(0).ToString(CultureInfo.InvariantCulture),
                    Name = reader.IsDBNull(1) ? null : reader.GetString(1),
                    Platforms = reader.IsDBNull(2) ? new List<string>() : new List<string> { reader.GetString(2) },
                    Year = reader.IsDBNull(3) ? null : (int)reader.GetInt64(3),
                    Developers = reader.IsDBNull(4) ? new List<string>() : new List<string> { reader.GetString(4) }
                });
            }

            return results;
        }

        public FetchedMetadata FetchResult(MetadataSearchResult result, CancellationToken cancelToken)
        {
            if (!IsReady || !long.TryParse(result?.Id, out var id))
            {
                return null;
            }

            using var connection = OpenReadOnly();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM games WHERE id = $id";
            command.Parameters.AddWithValue("$id", id);
            using var reader = command.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            var row = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < reader.FieldCount; i++)
            {
                row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            }

            reader.Close();
            return Convert(row, LoadImages(connection, id));
        }

        /// <summary>The automatic match: same name (or alternate name), on the game's platform.</summary>
        private Dictionary<string, object> FindBest(SqliteConnection connection, Game game)
        {

            var wanted = SteamStoreMetadata.NormalizeName(game.Name);
            if (wanted.IsNullOrEmpty())
            {
                return null;
            }

            var candidates = new List<Dictionary<string, object>>();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = @"SELECT * FROM games WHERE norm = $n
                    UNION SELECT g.* FROM games g JOIN names n ON n.id = g.id WHERE n.norm = $n";
                command.Parameters.AddWithValue("$n", wanted);
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    var row = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                    for (var i = 0; i < reader.FieldCount; i++)
                    {
                        row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                    }

                    candidates.Add(row);
                }
            }

            if (candidates.Count == 0)
            {
                return null;
            }

            var platforms = WantedPlatforms(library != null && game.PlatformIds.HasItems()
                ? game.PlatformIds.Select(id => library.Platforms[id]).Where(a => a != null)
                : game.Platforms);
            bool OnPlatform(Dictionary<string, object> row) =>
                platforms.Any(p => string.Equals(p, row["platform"] as string, StringComparison.OrdinalIgnoreCase));
            var best =
                candidates.Where(OnPlatform).OrderByDescending(a => (a["norm"] as string) == wanted).ThenByDescending(RatingCount).FirstOrDefault()
                ?? (platforms.Count == 0
                    ? candidates.OrderByDescending(a => (a["platform"] as string) == "Windows").ThenByDescending(RatingCount).FirstOrDefault()
                    : null);
            // Null when a platform is known but LaunchBox lists the game elsewhere: not the same game.
            return best;
        }

        private static long RatingCount(Dictionary<string, object> row) => row["rating_count"] is long count ? count : 0;

        private static List<(string File, string Type, string Region)> LoadImages(SqliteConnection connection, long id)
        {
            var list = new List<(string, string, string)>();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT file, type, region FROM images WHERE id = $id";
            command.Parameters.AddWithValue("$id", id);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                list.Add((reader.IsDBNull(0) ? null : reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2)));
            }

            return list;
        }

        private static FetchedMetadata Convert(Dictionary<string, object> row, List<(string File, string Type, string Region)> images)
        {
            static List<string> Split(object value) =>
                (value as string ?? string.Empty).Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

            var platform = row["platform"] as string;
            var spec = platform.IsNullOrEmpty() ? null
                : PlatformNames.FirstOrDefault(a => a.Value.Contains(platform, StringComparer.OrdinalIgnoreCase) && a.Key != "pc_linux").Key;
            var result = new FetchedMetadata
            {
                Name = (row["name"] as string)?.Trim(),
                Platforms = platform.IsNullOrEmpty() ? new List<MetadataProperty>()
                    : new List<MetadataProperty> { spec != null ? new MetadataSpecProperty(spec) : new MetadataNameProperty(platform) },
                Description = row["overview"] as string,
                Genres = Split(row["genres"]),
                Developers = Split(row["developer"]),
                Publishers = Split(row["publisher"]),
            };

            if (DateTime.TryParse(row["release_date"] as string, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var date))
            {
                result.ReleaseDate = new ReleaseDate(date.Year, date.Month, date.Day);
            }
            else if (row["release_year"] is long year && year > 1900)
            {
                result.ReleaseDate = new ReleaseDate((int)year);
            }

            // LaunchBox ratings are out of 5.
            if (row["rating"] is double rating && rating > 0 && RatingCount(row) > 0)
            {
                result.CommunityScore = (int)Math.Round(rating * 20);
            }

            if (row["max_players"] is long players && players > 0)
            {
                result.Features.Add(players > 1 ? "Multiplayer" : "Single Player");
            }

            if (row["cooperative"] is long coop && coop == 1)
            {
                result.Features.Add("Co-op");
            }

            if (row["esrb"] is string esrb && !esrb.IsNullOrWhiteSpace() && !esrb.StartsWith("Not Rated", StringComparison.OrdinalIgnoreCase))
            {
                result.AgeRatings.Add("ESRB " + esrb.Split(" - ").Last().Trim());
            }

            result.Links.Add(new Link("LaunchBox", GameUrl + row["id"]));
            if (row["wikipedia"] is string wiki && !wiki.IsNullOrWhiteSpace())
            {
                result.Links.Add(new Link("Wikipedia", wiki));
            }

            if (row["video"] is string video && !video.IsNullOrWhiteSpace())
            {
                result.Links.Add(new Link("Video", video));
            }

            // North American art first (the database's default), then any region.
            IEnumerable<string> Images(params string[] types) =>
                types.SelectMany(type => images.Where(a => a.Type == type && !a.File.IsNullOrEmpty())
                    .OrderByDescending(a => a.Region.IsNullOrEmpty() || a.Region == "North America" || a.Region == "United States")
                    .Select(a => ImageUrl + Uri.EscapeDataString(a.File).Replace("%2F", "/")));

            result.CoverUrls.AddRange(Images("Box - Front", "Box - Front - Reconstructed", "Fanart - Box - Front").Take(3));
            result.BackgroundUrls.AddRange(Images("Fanart - Background", "Screenshot - Gameplay", "Screenshot - Game Title").Take(3));
            return result;
        }

        /// <summary>Counts bytes read, for progress through the archive.</summary>
        private sealed class CountingStream : Stream
        {
            private readonly Stream inner;
            private long position;

            public CountingStream(Stream inner) => this.inner = inner;

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => position; set => throw new NotSupportedException(); }
            public override void Flush() { }

            public override int Read(byte[] buffer, int offset, int count)
            {
                var read = inner.Read(buffer, offset, count);
                position += read;
                return read;
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
