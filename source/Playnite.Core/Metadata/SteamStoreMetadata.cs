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
    /// Fills only fields that are empty, like upstream's default metadata download.
    /// </summary>
    public class SteamStoreMetadata
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly HttpClient sharedClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

        private readonly GameDatabase database;

        /// <summary>HTTP GET returning text; replaceable for tests.</summary>
        public Func<string, string> GetText { get; set; } = url => sharedClient.GetStringAsync(url).GetAwaiter().GetResult();

        /// <summary>HTTP GET returning bytes (images); null when missing.</summary>
        public Func<string, byte[]> GetBytes { get; set; } = url =>
        {
            using var response = sharedClient.GetAsync(url).GetAwaiter().GetResult();
            return response.IsSuccessStatusCode ? response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult() : null;
        };

        /// <summary>Store language for descriptions and genre names.</summary>
        public string Language { get; set; } = "english";

        /// <summary>
        /// Which fields to fill, by upstream's metadata field names (Description, Genre, Developer,
        /// Publisher, Feature, ReleaseDate, CriticScore, Links, CoverImage, BackgroundImage).
        /// </summary>
        public Func<string, bool> IsFieldEnabled { get; set; } = _ => true;

        public SteamStoreMetadata(GameDatabase database)
        {
            this.database = database;
        }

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

        /// <summary>Downloads metadata for one game and fills its empty fields.</summary>
        public MetadataResult Update(Game game, CancellationToken cancelToken = default)
        {
            var appId = FindAppId(game);
            if (appId == null)
            {
                return MetadataResult.NotFound;
            }

            var json = JObject.Parse(GetText($"https://store.steampowered.com/api/appdetails?appids={appId}&l={Language}"));
            var entry = json[appId];
            if (entry?["success"]?.Value<bool>() != true || entry["data"] is not JObject data)
            {
                return MetadataResult.NotFound;
            }

            cancelToken.ThrowIfCancellationRequested();
            var current = database.Games[game.Id];
            if (current == null)
            {
                return MetadataResult.NotFound;
            }

            var changed = Apply(current, appId, data, cancelToken);
            if (changed)
            {
                database.Games.Update(current);
            }

            return changed ? MetadataResult.Updated : MetadataResult.NothingNew;
        }

        private bool Apply(Game game, string appId, JObject data, CancellationToken cancelToken)
        {
            var changed = false;
            if (IsFieldEnabled("Description") && game.Description.IsNullOrWhiteSpace())
            {
                var description = (string)data["about_the_game"] ?? (string)data["detailed_description"] ?? (string)data["short_description"];
                if (!description.IsNullOrWhiteSpace())
                {
                    game.Description = description.Trim();
                    changed = true;
                }
            }

            changed |= IsFieldEnabled("Genre") && FillIds(game.GenreIds, ids => game.GenreIds = ids, database.Genres, Names(data["genres"], "description"));
            changed |= IsFieldEnabled("Developer") && FillIds(game.DeveloperIds, ids => game.DeveloperIds = ids, database.Companies, Strings(data["developers"]));
            changed |= IsFieldEnabled("Publisher") && FillIds(game.PublisherIds, ids => game.PublisherIds = ids, database.Companies, Strings(data["publishers"]));
            changed |= IsFieldEnabled("Feature") && FillIds(game.FeatureIds, ids => game.FeatureIds = ids, database.Features, Names(data["categories"], "description"));

            if (IsFieldEnabled("ReleaseDate") && game.ReleaseDate == null && ParseReleaseDate((string)data["release_date"]?["date"]) is ReleaseDate date)
            {
                game.ReleaseDate = date;
                changed = true;
            }

            if (IsFieldEnabled("CriticScore") && game.CriticScore == null && data["metacritic"]?["score"]?.Value<int>() is int score && score > 0)
            {
                game.CriticScore = score;
                changed = true;
            }

            var links = game.Links?.ToList() ?? new List<Link>();
            var before = links.Count;
            AddLink(links, "Steam", $"https://store.steampowered.com/app/{appId}");
            AddLink(links, "Website", (string)data["website"]);
            AddLink(links, "Steam community", $"https://steamcommunity.com/app/{appId}");
            if (IsFieldEnabled("Links") && links.Count != before)
            {
                game.Links = new System.Collections.ObjectModel.ObservableCollection<Link>(links);
                changed = true;
            }

            if (IsFieldEnabled("CoverImage") && game.CoverImage.IsNullOrEmpty())
            {
                var cover = AddImage(game, cancelToken,
                    $"https://shared.steamstatic.com/store_item_assets/steam/apps/{appId}/library_600x900_2x.jpg",
                    $"https://shared.steamstatic.com/store_item_assets/steam/apps/{appId}/library_600x900.jpg");
                if (cover != null)
                {
                    game.CoverImage = cover;
                    changed = true;
                }
            }

            if (IsFieldEnabled("BackgroundImage") && game.BackgroundImage.IsNullOrEmpty())
            {
                var background = AddImage(game, cancelToken,
                    $"https://shared.steamstatic.com/store_item_assets/steam/apps/{appId}/library_hero.jpg",
                    (string)data["background_raw"],
                    (string)data["screenshots"]?.FirstOrDefault()?["path_full"]);
                if (background != null)
                {
                    game.BackgroundImage = background;
                    changed = true;
                }
            }

            return changed;
        }

        private static IEnumerable<string> Strings(JToken token) =>
            (token as JArray)?.Select(a => ((string)a)?.Trim()).Where(a => !a.IsNullOrEmpty()) ?? Enumerable.Empty<string>();

        private static IEnumerable<string> Names(JToken token, string field) =>
            (token as JArray)?.Select(a => ((string)a[field])?.Trim()).Where(a => !a.IsNullOrEmpty()) ?? Enumerable.Empty<string>();

        private static bool FillIds<T>(List<Guid> current, Action<List<Guid>> set, IItemCollection<T> collection, IEnumerable<string> names) where T : DatabaseObject
        {
            var list = names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (current.HasItems() || list.Count == 0)
            {
                return false;
            }

            set(collection.Add(list).Select(a => a.Id).ToList());
            return true;
        }

        private static void AddLink(List<Link> links, string name, string url)
        {
            if (!url.IsNullOrWhiteSpace() && !links.Any(a => string.Equals(a.Url?.TrimEnd('/'), url.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)))
            {
                links.Add(new Link(name, url));
            }
        }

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

        private string AddImage(Game game, CancellationToken cancelToken, params string[] urls)
        {
            foreach (var url in urls.Where(a => !a.IsNullOrWhiteSpace()))
            {
                cancelToken.ThrowIfCancellationRequested();
                byte[] bytes;
                try
                {
                    bytes = GetBytes(url);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    logger.Debug($"Image not available: {url}: {e.Message}");
                    continue;
                }

                if (bytes == null || bytes.Length == 0)
                {
                    continue;
                }

                var extension = Path.GetExtension(new Uri(url).AbsolutePath);
                var temp = Path.Combine(PlaynitePaths.TempPath, Guid.NewGuid() + (extension.IsNullOrEmpty() ? ".jpg" : extension));
                try
                {
                    Directory.CreateDirectory(PlaynitePaths.TempPath);
                    File.WriteAllBytes(temp, bytes);
                    var added = database.AddFile(temp, game.Id, true, cancelToken);
                    if (!added.IsNullOrEmpty())
                    {
                        return added;
                    }
                }
                finally
                {
                    FileSystem.DeleteFile(temp);
                }
            }

            return null;
        }
    }
}
