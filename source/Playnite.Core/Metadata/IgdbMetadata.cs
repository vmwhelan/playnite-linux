using Newtonsoft.Json.Linq;
using Playnite.Libraries;
using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;

namespace Playnite.Metadata
{
    /// <summary>
    /// Metadata from IGDB (igdb.com), the source upstream Playnite uses by default. Talks to the
    /// official IGDB API, which needs a free Twitch developer application (client id and secret,
    /// from dev.twitch.tv). Steam games are matched by app id, others by exact name (or an
    /// alternative name), preferring the same release year.
    /// </summary>
    public class IgdbMetadata : IMetadataSource
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        public const string ApiUrl = "https://api.igdb.com/v4/";
        public const string ImageUrl = "https://images.igdb.com/igdb/image/upload/";

        private const string GameFields =
            "name,alternative_names.name,summary,storyline,first_release_date,aggregated_rating,rating,url," +
            "genres.name,themes.name,game_modes.name,player_perspectives.name," +
            "involved_companies.company.name,involved_companies.developer,involved_companies.publisher," +
            "cover.image_id,artworks.image_id,screenshots.image_id,websites.url,websites.category,websites.type," +
            "franchises.name,collections.name,platforms.name,release_dates.region,release_dates.release_region";

        private const string SearchFields = "name,first_release_date,platforms.name,involved_companies.company.name,involved_companies.developer";

        private readonly Func<string> clientId;
        private readonly Func<string> clientSecret;
        private string token;
        private DateTime tokenExpires;
        private DateTime lastRequest;
        private readonly object tokenLock = new object();

        public string Id => "igdb";
        public string Name => "IGDB";
        public bool IsReady => !clientId().IsNullOrWhiteSpace() && !clientSecret().IsNullOrWhiteSpace();

        /// <summary>HTTP POST (url, body, headers) returning text; replaceable for tests.</summary>
        public Func<string, string, IDictionary<string, string>, string> Post { get; set; } = (url, body, headers) =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(body ?? string.Empty, Encoding.UTF8, "text/plain")
            };
            foreach (var header in headers ?? new Dictionary<string, string>())
            {
                request.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            using var response = MetadataUpdater.SharedClient.SendAsync(request).GetAwaiter().GetResult();
            var text = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"{(int)response.StatusCode} {response.ReasonPhrase}: {Trim(text)}");
            }

            return text;
        };

        /// <summary>IGDB allows 4 requests a second.</summary>
        public TimeSpan RequestSpacing { get; set; } = TimeSpan.FromMilliseconds(260);

        public IgdbMetadata(Func<string> clientId, Func<string> clientSecret)
        {
            this.clientId = clientId;
            this.clientSecret = clientSecret;
        }

        private static string Trim(string text) => text == null ? string.Empty : text.Length > 300 ? text.Substring(0, 300) : text;

        /// <summary>Checks the credentials; returns null when they work, else the error.</summary>
        public string TestConnection()
        {
            try
            {
                lock (tokenLock)
                {
                    token = null;
                }

                Query("games", "fields name; limit 1;");
                return null;
            }
            catch (Exception e)
            {
                return e.Message;
            }
        }

        private string GetToken()
        {
            lock (tokenLock)
            {
                if (token != null && DateTime.UtcNow < tokenExpires)
                {
                    return token;
                }

                var url = "https://id.twitch.tv/oauth2/token?client_id=" + Uri.EscapeDataString(clientId().Trim()) +
                    "&client_secret=" + Uri.EscapeDataString(clientSecret().Trim()) + "&grant_type=client_credentials";
                var json = JObject.Parse(Post(url, string.Empty, null));
                token = (string)json["access_token"] ?? throw new InvalidOperationException("Twitch gave no access token. Check the IGDB client id and secret.");
                var seconds = json["expires_in"]?.Value<double>() ?? 3600;
                tokenExpires = DateTime.UtcNow.AddSeconds(Math.Max(60, seconds - 300));
                return token;
            }
        }

        /// <summary>Runs an Apicalypse query against an IGDB endpoint.</summary>
        public JArray Query(string endpoint, string body)
        {
            var wait = lastRequest + RequestSpacing - DateTime.UtcNow;
            if (wait > TimeSpan.Zero)
            {
                Thread.Sleep(wait);
            }

            lastRequest = DateTime.UtcNow;
            var headers = new Dictionary<string, string>
            {
                ["Client-ID"] = clientId().Trim(),
                ["Authorization"] = "Bearer " + GetToken(),
                ["Accept"] = "application/json"
            };
            return JArray.Parse(Post(ApiUrl + endpoint, body, headers));
        }

        private static string Quote(string text) => "\"" + (text ?? string.Empty).Replace("\\", " ").Replace("\"", " ") + "\"";

        /// <summary>The IGDB game for a Playnite game, or null.</summary>
        public JObject FindGame(Game game, CancellationToken cancelToken)
        {
            if (game.PluginId == SteamLibrary.PluginId && !SteamLibrary.IsShortcutId(game.GameId) && uint.TryParse(game.GameId, out _))
            {
                // Steam is IGDB external source 1 ("category" in older API versions).
                var external = Query("external_games", $"fields game,category,external_game_source; where uid = {Quote(game.GameId)}; limit 20;");
                var gameId = external.FirstOrDefault(a => a["category"]?.Value<int>() == 1 || a["external_game_source"]?.Value<int>() == 1)?["game"];
                if (gameId != null)
                {
                    cancelToken.ThrowIfCancellationRequested();
                    var byId = Query("games", $"fields {GameFields}; where id = {gameId};");
                    if (byId.FirstOrDefault() is JObject found)
                    {
                        return found;
                    }
                }
            }

            cancelToken.ThrowIfCancellationRequested();
            var name = game.Name ?? string.Empty;
            var results = Query("games", $"search {Quote(name)}; fields {GameFields}; limit 30;").OfType<JObject>().ToList();
            var wanted = SteamStoreMetadata.NormalizeName(name);
            bool Matches(JObject item) =>
                SteamStoreMetadata.NormalizeName((string)item["name"]) == wanted ||
                (item["alternative_names"] as JArray)?.Any(a => SteamStoreMetadata.NormalizeName((string)a["name"]) == wanted) == true;

            var matches = results.Where(Matches).ToList();
            if (matches.Count == 0)
            {
                return null;
            }

            var year = game.ReleaseDate?.Year;
            return matches.FirstOrDefault(a => year != null && ReleaseYear(a) == year) ?? matches[0];
        }

        private static int? ReleaseYear(JObject item) =>
            item["first_release_date"]?.Value<long>() is long seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime.Year : null;

        public FetchedMetadata Fetch(Game game, CancellationToken cancelToken)
        {
            var item = FindGame(game, cancelToken);
            return item == null ? null : Convert(item);
        }

        public List<MetadataSearchResult> Search(string query, CancellationToken cancelToken)
        {
            if (query.IsNullOrWhiteSpace())
            {
                return new List<MetadataSearchResult>();
            }

            return Query("games", $"search {Quote(query.Trim())}; fields {SearchFields}; limit 50;").OfType<JObject>().Select(item => new MetadataSearchResult
            {
                Id = (string)item["id"],
                Name = (string)item["name"],
                Year = ReleaseYear(item),
                Platforms = (item["platforms"] as JArray)?.Select(a => (string)a["name"]).Where(a => !a.IsNullOrEmpty()).ToList() ?? new List<string>(),
                Developers = (item["involved_companies"] as JArray)?.Where(a => a["developer"]?.Value<bool>() == true)
                    .Select(a => (string)a["company"]?["name"]).Where(a => !a.IsNullOrEmpty()).ToList() ?? new List<string>()
            }).ToList();
        }

        public FetchedMetadata FetchResult(MetadataSearchResult result, CancellationToken cancelToken)
        {
            if (!long.TryParse(result?.Id, out var id))
            {
                return null;
            }

            return Query("games", $"fields {GameFields}; where id = {id};").FirstOrDefault() is JObject item ? Convert(item) : null;
        }

        public string FindMatchId(Game game, CancellationToken cancelToken) => (string)FindGame(game, cancelToken)?["id"];

        /// <summary>Maps an IGDB game to Playnite fields, as upstream's IGDB metadata does.</summary>
        public static FetchedMetadata Convert(JObject item)
        {
            IEnumerable<string> Names(string field) =>
                (item[field] as JArray)?.Select(a => ((string)a["name"])?.Trim()).Where(a => !a.IsNullOrEmpty()) ?? Enumerable.Empty<string>();
            IEnumerable<string> Companies(string role) =>
                (item["involved_companies"] as JArray)?.Where(a => a[role]?.Value<bool>() == true)
                    .Select(a => ((string)a["company"]?["name"])?.Trim()).Where(a => !a.IsNullOrEmpty()) ?? Enumerable.Empty<string>();
            IEnumerable<string> Images(string field, string size) =>
                (item[field] as JArray)?.Select(a => (string)a["image_id"]).Where(a => !a.IsNullOrEmpty())
                    .Select(id => $"{ImageUrl}{size}/{id}.jpg") ?? Enumerable.Empty<string>();

            var description = (string)item["summary"];
            var storyline = (string)item["storyline"];
            if (!storyline.IsNullOrWhiteSpace())
            {
                description = description.IsNullOrWhiteSpace() ? storyline : description + "\n\n" + storyline;
            }

            var result = new FetchedMetadata
            {
                Name = ((string)item["name"])?.Trim(),
                Description = description?.Trim(),
                Genres = Names("genres").ToList(),
                Tags = Names("themes").ToList(),
                Features = Names("game_modes").Concat(Names("player_perspectives")).Select(FeatureName).ToList(),
                Developers = Companies("developer").ToList(),
                Publishers = Companies("publisher").ToList(),
                Series = Names("franchises").Concat(Names("collections")).ToList(),
                CriticScore = item["aggregated_rating"]?.Value<double?>() is double critic ? (int)Math.Round(critic) : null,
                CommunityScore = item["rating"]?.Value<double?>() is double community ? (int)Math.Round(community) : null,
            };

            foreach (var platform in (item["platforms"] as JArray ?? new JArray()).OfType<JObject>())
            {
                if (platform["id"]?.Value<long>() is long platformId && MetadataIds.PlatformFromIgdb(platformId, (string)platform["name"]) is { } property)
                {
                    result.Platforms.Add(property);
                }
            }

            // Release regions: "release_region" in the current API, "region" before.
            foreach (var release in (item["release_dates"] as JArray ?? new JArray()).OfType<JObject>())
            {
                var region = release["release_region"]?.Type == JTokenType.Integer ? release["release_region"].Value<long>()
                    : release["region"]?.Type == JTokenType.Integer ? release["region"].Value<long>() : 0;
                if (region > 0 && MetadataIds.RegionFromIgdb(region) is MetadataSpecProperty spec && !result.Regions.OfType<MetadataSpecProperty>().Any(a => a.Id == spec.Id))
                {
                    result.Regions.Add(spec);
                }
            }

            if (item["first_release_date"]?.Value<long>() is long seconds)
            {
                result.ReleaseDate = new ReleaseDate(DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime.Date);
            }

            if (item["cover"]?["image_id"] is JToken cover)
            {
                result.CoverUrls.Add($"{ImageUrl}t_cover_big_2x/{cover}.jpg");
                result.CoverUrls.Add($"{ImageUrl}t_cover_big/{cover}.jpg");
            }

            result.BackgroundUrls.AddRange(Images("artworks", "t_1080p").Take(2));
            result.BackgroundUrls.AddRange(Images("screenshots", "t_1080p").Take(2));

            if (!((string)item["url"]).IsNullOrWhiteSpace())
            {
                result.Links.Add(new Link("IGDB", (string)item["url"]));
            }

            foreach (var site in (item["websites"] as JArray ?? new JArray()).OfType<JObject>())
            {
                var url = (string)site["url"];
                var kind = site["type"]?.Value<int?>() ?? site["category"]?.Value<int?>();
                var name = WebsiteName(kind, url);
                if (!url.IsNullOrWhiteSpace() && name != null)
                {
                    result.Links.Add(new Link(name, url));
                }
            }

            return result;
        }

        /// <summary>IGDB game modes as upstream names them ("Single player" becomes "Single Player").</summary>
        public static string FeatureName(string name) =>
            name.IsNullOrWhiteSpace() ? name : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name.ToLowerInvariant())
                .Replace("Massively Multiplayer Online (Mmo)", "MMO").Replace("Co-Operative", "Co-op");

        /// <summary>IGDB website types (same numbers in "category" and "type").</summary>
        public static string WebsiteName(int? kind, string url) => kind switch
        {
            1 => "Official Website",
            2 => "Community Wiki",
            3 => "Wikipedia",
            4 => "Facebook",
            5 => "Twitter",
            6 => "Twitch",
            8 => "Instagram",
            9 => "YouTube",
            13 => "Steam",
            14 => "Subreddit",
            15 => "itch.io",
            16 => "Epic Games Store",
            17 => "GOG",
            18 => "Discord",
            19 => "Bluesky",
            _ => null
        };
    }
}
