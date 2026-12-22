using Newtonsoft.Json.Linq;
using Playnite.Libraries;
using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;

namespace Playnite.Metadata
{
    /// <summary>
    /// Artwork from SteamGridDB (steamgriddb.com): community-made covers (600×900 grids), backgrounds (heroes) and
    /// icons, the only source with icons. Needs a free API key (steamgriddb.com › Preferences › API). Steam games are
    /// matched by app id, others by exact name, preferring the same release year. Adult, humor and epilepsy-warning
    /// images are left out.
    /// </summary>
    public class SteamGridDbMetadata : IMetadataSource
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        public const string ApiUrl = "https://www.steamgriddb.com/api/v2/";
        private const string Filters = "nsfw=false&humor=false&epilepsy=false";

        private readonly Func<string> apiKey;
        private DateTime lastRequest;
        private readonly object requestLock = new object();

        public string Id => "steamgriddb";
        public string Name => "SteamGridDB";
        public bool IsReady => !apiKey().IsNullOrWhiteSpace();

        /// <summary>HTTP GET (url, API key) returning text; replaceable for tests. The key is never logged.</summary>
        public Func<string, string, string> Get { get; set; } = (url, key) =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
            using var response = MetadataUpdater.SharedClient.SendAsync(request).GetAwaiter().GetResult();
            var text = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(response.StatusCode == System.Net.HttpStatusCode.Unauthorized
                    ? "SteamGridDB didn't accept the API key."
                    : $"{(int)response.StatusCode} {response.ReasonPhrase}", null, response.StatusCode);
            }

            return text;
        };

        public TimeSpan RequestSpacing { get; set; } = TimeSpan.FromMilliseconds(250);

        public SteamGridDbMetadata(Func<string> apiKey)
        {
            this.apiKey = apiKey;
        }

        /// <summary>The API's data array or object, or null (not found, or success false).</summary>
        private JToken Query(string path)
        {
            lock (requestLock)
            {
                var wait = lastRequest + RequestSpacing - DateTime.UtcNow;
                if (wait > TimeSpan.Zero)
                {
                    Thread.Sleep(wait);
                }

                lastRequest = DateTime.UtcNow;
            }

            var text = Get(ApiUrl + path, apiKey()?.Trim());
            if (text == null)
            {
                return null;
            }

            var json = JObject.Parse(text);
            return json.Value<bool?>("success") == false ? null : json["data"];
        }

        public string TestConnection()
        {
            try
            {
                Query("search/autocomplete/portal");
                return null;
            }
            catch (Exception e)
            {
                return e.Message;
            }
        }

        private static int? Year(JToken item) =>
            item?["release_date"]?.Type == JTokenType.Integer ? DateTimeOffset.FromUnixTimeSeconds((long)item["release_date"]).Year : null;

        private List<JObject> Autocomplete(string name) =>
            name.IsNullOrWhiteSpace() ? new List<JObject>() : (Query("search/autocomplete/" + Uri.EscapeDataString(name.Trim())) as JArray)?.OfType<JObject>().ToList() ?? new List<JObject>();

        /// <summary>SteamGridDB's game id for a game: by Steam app id, else by exact name.</summary>
        public long? FindGameId(Game game, CancellationToken cancelToken)
        {
            if (game.PluginId == SteamLibrary.PluginId && !SteamLibrary.IsShortcutId(game.GameId) && uint.TryParse(game.GameId, out var appId))
            {
                cancelToken.ThrowIfCancellationRequested();
                if (Query($"games/steam/{appId}") is JObject bySteam && bySteam.Value<long?>("id") is long id)
                {
                    return id;
                }
            }

            cancelToken.ThrowIfCancellationRequested();
            var wanted = SteamStoreMetadata.NormalizeName(game.Name);
            var matches = Autocomplete(game.Name).Where(a => SteamStoreMetadata.NormalizeName((string)a["name"]) == wanted).ToList();
            if (matches.Count == 0)
            {
                return null;
            }

            var year = game.ReleaseDate?.Year;
            return (matches.FirstOrDefault(a => year != null && Year(a) == year) ?? matches[0]).Value<long?>("id");
        }

        private List<string> Images(string kind, long gameId, string extra, CancellationToken cancelToken)
        {
            cancelToken.ThrowIfCancellationRequested();
            var items = Query($"{kind}/game/{gameId}?{Filters}{extra}") as JArray;
            return items?.OfType<JObject>()
                .OrderByDescending(a => a.Value<int?>("score") ?? 0)
                .Select(a => (string)a["url"])
                .Where(a => Uri.TryCreate(a, UriKind.Absolute, out _))
                .ToList() ?? new List<string>();
        }

        private FetchedMetadata FetchById(long gameId, string name, CancellationToken cancelToken) => new FetchedMetadata
        {
            Name = name,
            // Vertical grids, as Playnite's covers (600×900 and the older 342×482 / 660×930).
            CoverUrls = Images("grids", gameId, "&dimensions=600x900,342x482,660x930", cancelToken),
            BackgroundUrls = Images("heroes", gameId, string.Empty, cancelToken),
            IconUrls = Images("icons", gameId, string.Empty, cancelToken)
        };

        public FetchedMetadata Fetch(Game game, CancellationToken cancelToken)
        {
            var id = FindGameId(game, cancelToken);
            if (id == null)
            {
                return null;
            }

            var name = Query($"games/id/{id}")?["name"]?.ToString();
            var result = FetchById(id.Value, name, cancelToken);
            logger.Info($"SteamGridDB: {game.Name} is game {id}: {result.CoverUrls.Count} covers, {result.BackgroundUrls.Count} backgrounds, {result.IconUrls.Count} icons.");
            return result;
        }

        public List<MetadataSearchResult> Search(string query, CancellationToken cancelToken) =>
            Autocomplete(query).Select(a => new MetadataSearchResult
            {
                Id = a.Value<long>("id").ToString(),
                Name = (string)a["name"],
                Year = Year(a)
            }).ToList();

        public FetchedMetadata FetchResult(MetadataSearchResult result, CancellationToken cancelToken) =>
            long.TryParse(result?.Id, out var id) ? FetchById(id, result.Name, cancelToken) : null;

        public string FindMatchId(Game game, CancellationToken cancelToken) => FindGameId(game, cancelToken)?.ToString();
    }
}
