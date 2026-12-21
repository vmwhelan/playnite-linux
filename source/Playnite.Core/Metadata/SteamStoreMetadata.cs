using Newtonsoft.Json.Linq;
using Playnite.Common;
using Playnite.Database;
using Playnite.Libraries;
using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;

namespace Playnite.Metadata
{
    /// <summary>What a metadata download changed.</summary>
    public enum MetadataResult
    {
        NotFound,
        NothingNew,
        Updated
    }

    /// <summary>
    /// Game metadata from the public Steam Store API (no account or key): description,
    /// genres, developers, publishers, features, release date, critic score, links and
    /// artwork. Games from Steam use their app id; others are looked up by exact name.
    /// </summary>
    public class SteamStoreMetadata : IMetadataSource
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private readonly MetadataUpdater downloader;

        public string Id => "steam";
        public string Name => "Steam Store";
        public bool IsReady => true;

        /// <summary>HTTP GET returning text; replaceable for tests.</summary>
        public Func<string, string> GetText { get; set; } = url => MetadataUpdater.SharedClient.GetStringAsync(url).GetAwaiter().GetResult();

        /// <summary>HTTP GET returning bytes (images), used by <see cref="Update"/>.</summary>
        public Func<string, byte[]> GetBytes { get => downloader.GetBytes; set => downloader.GetBytes = value; }

        /// <summary>Store language for descriptions and genre names.</summary>
        public string Language { get; set; } = "english";

        /// <summary>Which fields <see cref="Update"/> fills, by upstream's metadata field names.</summary>
        public Func<string, bool> IsFieldEnabled { get => downloader.IsFieldEnabled; set => downloader.IsFieldEnabled = value; }

        public SteamStoreMetadata(GameDatabase database)
        {
            downloader = new MetadataUpdater(database, new[] { this });
        }

        /// <summary>Downloads Steam Store metadata for one game and fills its empty fields.</summary>
        public MetadataResult Update(Game game, CancellationToken cancelToken = default) => downloader.Update(game, cancelToken);

        /// <summary>Steam app id of a game: its own for Steam games, else a store search by name.</summary>
        public string FindAppId(Game game)
        {
            if (game.PluginId == SteamLibrary.PluginId && !SteamLibrary.IsShortcutId(game.GameId) && uint.TryParse(game.GameId, out _))
            {
                return game.GameId;
            }

            var url = $"https://store.steampowered.com/api/storesearch/?l={Language}&cc=US&term={Uri.EscapeDataString(game.Name ?? string.Empty)}";
            var items = JObject.Parse(GetText(url))["items"] as JArray;
            var wanted = NormalizeName(game.Name);
            return items?
                .Where(a => (string)a["type"] == "app" || a["type"] == null)
                .FirstOrDefault(a => NormalizeName((string)a["name"]) == wanted)?["id"]?.ToString();
        }

        /// <summary>"The Witcher® 3: Wild Hunt" and "the witcher 3 wild hunt" compare equal.</summary>
        public static string NormalizeName(string name)
        {
            if (name.IsNullOrWhiteSpace())
            {
                return string.Empty;
            }

            var text = Regex.Replace(name.ToLowerInvariant(), @"[®™©]", string.Empty);
            text = Regex.Replace(text, @"[^\p{L}\p{N}]+", " ");
            return text.Trim();
        }

        public FetchedMetadata Fetch(Game game, CancellationToken cancelToken)
        {
            var appId = FindAppId(game);
            if (appId == null)
            {
                return null;
            }

            cancelToken.ThrowIfCancellationRequested();
            return FetchApp(appId);
        }

        public string FindMatchId(Game game, CancellationToken cancelToken) => FindAppId(game);

        public List<MetadataSearchResult> Search(string query, CancellationToken cancelToken)
        {
            if (query.IsNullOrWhiteSpace())
            {
                return new List<MetadataSearchResult>();
            }

            var url = $"https://store.steampowered.com/api/storesearch/?l={Language}&cc=US&term={Uri.EscapeDataString(query.Trim())}";
            var items = JObject.Parse(GetText(url))["items"] as JArray ?? new JArray();
            return items.OfType<JObject>()
                .Where(a => (string)a["type"] == "app" || a["type"] == null)
                .Select(a => new MetadataSearchResult
                {
                    Id = a["id"]?.ToString(),
                    Name = (string)a["name"],
                    Platforms = new[] { ("windows", "Windows"), ("mac", "macOS"), ("linux", "Linux") }
                        .Where(p => a["platforms"]?[p.Item1]?.Value<bool>() == true).Select(p => p.Item2).ToList()
                }).ToList();
        }

        public FetchedMetadata FetchResult(MetadataSearchResult result, CancellationToken cancelToken) =>
            uint.TryParse(result?.Id, out _) ? FetchApp(result.Id) : null;

        /// <summary>Store data of one app id.</summary>
        public FetchedMetadata FetchApp(string appId)
        {
            var json = JObject.Parse(GetText($"https://store.steampowered.com/api/appdetails?appids={appId}&l={Language}"));
            var entry = json[appId];
            if (entry?["success"]?.Value<bool>() != true || entry["data"] is not JObject data)
            {
                return null;
            }

            var result = new FetchedMetadata
            {
                Name = ((string)data["name"])?.Trim(),
                Platforms = new[] { ("windows", "pc_windows"), ("mac", "macintosh"), ("linux", "pc_linux") }
                    .Where(p => data["platforms"]?[p.Item1]?.Value<bool>() == true)
                    .Select(p => (MetadataProperty)new MetadataSpecProperty(p.Item2)).ToList(),
                Description = ((string)data["about_the_game"] ?? (string)data["detailed_description"] ?? (string)data["short_description"])?.Trim(),
                Genres = Names(data["genres"], "description").ToList(),
                Developers = Strings(data["developers"]).ToList(),
                Publishers = Strings(data["publishers"]).ToList(),
                Features = Names(data["categories"], "description").ToList(),
                ReleaseDate = ParseReleaseDate((string)data["release_date"]?["date"]),
                CriticScore = data["metacritic"]?["score"]?.Value<int>() is int score && score > 0 ? score : null,
                CoverUrls =
                {
                    $"https://shared.steamstatic.com/store_item_assets/steam/apps/{appId}/library_600x900_2x.jpg",
                    $"https://shared.steamstatic.com/store_item_assets/steam/apps/{appId}/library_600x900.jpg"
                },
                BackgroundUrls = new[]
                {
                    $"https://shared.steamstatic.com/store_item_assets/steam/apps/{appId}/library_hero.jpg",
                    (string)data["background_raw"],
                    (string)data["screenshots"]?.FirstOrDefault()?["path_full"]
                }.Where(a => !a.IsNullOrWhiteSpace()).ToList()
            };

            result.Links.Add(new Link("Steam", $"https://store.steampowered.com/app/{appId}"));
            if (!((string)data["website"]).IsNullOrWhiteSpace())
            {
                result.Links.Add(new Link("Website", (string)data["website"]));
            }

            result.Links.Add(new Link("Steam community", $"https://steamcommunity.com/app/{appId}"));
            return result;
        }

        private static IEnumerable<string> Strings(JToken token) =>
            (token as JArray)?.Select(a => ((string)a)?.Trim()).Where(a => !a.IsNullOrEmpty()) ?? Enumerable.Empty<string>();

        private static IEnumerable<string> Names(JToken token, string field) =>
            (token as JArray)?.Select(a => ((string)a[field])?.Trim()).Where(a => !a.IsNullOrEmpty()) ?? Enumerable.Empty<string>();

        /// <summary>Steam formats: "9 Nov, 2023", "Nov 9, 2023", "Nov 2023", "2023". Others (e.g. "Coming soon") give null.</summary>
        public static ReleaseDate? ParseReleaseDate(string text)
        {
            if (text.IsNullOrWhiteSpace())
            {
                return null;
            }

            var formats = new[] { "d MMM, yyyy", "MMM d, yyyy", "d MMM yyyy", "MMM d yyyy", "dd MMM, yyyy", "MMM dd, yyyy" };
            if (DateTime.TryParseExact(text.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                return new ReleaseDate(date);
            }

            if (DateTime.TryParseExact(text.Trim(), new[] { "MMM yyyy", "MMMM yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var month))
            {
                return new ReleaseDate(month.Year, month.Month);
            }

            return int.TryParse(text.Trim(), out var year) && year > 1950 && year < 2200 ? new ReleaseDate(year) : null;
        }
    }
}
