using Playnite.Common;
using Playnite.Database;
using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;

namespace Playnite.Metadata
{
    /// <summary>What one source knows about a game. Empty lists and nulls mean "not known".</summary>
    public class FetchedMetadata
    {
        public string Description { get; set; }
        public List<string> Genres { get; set; } = new();
        public List<string> Developers { get; set; } = new();
        public List<string> Publishers { get; set; } = new();
        public List<string> Features { get; set; } = new();
        public List<string> Tags { get; set; } = new();
        public List<string> Series { get; set; } = new();
        public List<string> AgeRatings { get; set; } = new();
        public ReleaseDate? ReleaseDate { get; set; }
        public int? CriticScore { get; set; }
        public int? CommunityScore { get; set; }
        public List<Link> Links { get; set; } = new();

        /// <summary>Image URLs, best first; the first one that downloads is used.</summary>
        public List<string> CoverUrls { get; set; } = new();
        public List<string> BackgroundUrls { get; set; } = new();
        public List<string> IconUrls { get; set; } = new();
    }

    /// <summary>A metadata provider (Steam Store, IGDB, LaunchBox...).</summary>
    public interface IMetadataSource
    {
        /// <summary>Stable id, used in settings.</summary>
        string Id { get; }

        string Name { get; }

        /// <summary>False when the source isn't set up (no API credentials, no local database).</summary>
        bool IsReady { get; }

        /// <summary>Looks the game up; null when not found.</summary>
        FetchedMetadata Fetch(Game game, CancellationToken cancelToken);
    }

    /// <summary>
    /// Fills a game's empty fields from metadata sources in priority order, like upstream's
    /// metadata download with its default "only empty fields" setting: each field comes from the
    /// first source that has it. A source is asked only when a field it could fill is still empty.
    /// </summary>
    public class MetadataUpdater
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        internal static readonly HttpClient SharedClient = CreateClient();

        private readonly GameDatabase database;

        public MetadataUpdater(GameDatabase database, IEnumerable<IMetadataSource> sources = null)
        {
            this.database = database;
            Sources = sources?.ToList() ?? new List<IMetadataSource>();
        }

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Playnite-Linux");
            return client;
        }

        /// <summary>Sources in priority order. Sources that aren't ready are skipped.</summary>
        public List<IMetadataSource> Sources { get; set; }

        /// <summary>HTTP GET returning bytes (images); null when missing. Replaceable for tests.</summary>
        public Func<string, byte[]> GetBytes { get; set; } = url =>
        {
            using var response = SharedClient.GetAsync(url).GetAwaiter().GetResult();
            return response.IsSuccessStatusCode ? response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult() : null;
        };

        /// <summary>Which fields to fill, by upstream's metadata field names.</summary>
        public Func<string, bool> IsFieldEnabled { get; set; } = _ => true;

        /// <summary>When set, gives the sources for each update (settings can change between them).</summary>
        public Func<IEnumerable<IMetadataSource>> SourceProvider { get; set; }

        private List<IMetadataSource> CurrentSources => SourceProvider?.Invoke()?.ToList() ?? Sources;

        public bool HasReadySource => CurrentSources.Any(a => a.IsReady);

        /// <summary>Downloads metadata for one game and fills its empty fields.</summary>
        public MetadataResult Update(Game game, CancellationToken cancelToken = default)
        {
            var found = false;
            var changed = false;
            var current = database.Games[game.Id] ?? game;
            foreach (var source in CurrentSources.Where(a => a.IsReady))
            {
                cancelToken.ThrowIfCancellationRequested();
                if (!HasEmptyField(current))
                {
                    break;
                }

                FetchedMetadata data;
                try
                {
                    data = source.Fetch(current, cancelToken);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    logger.Error(e, $"{source.Name} metadata failed for {current.Name}");
                    continue;
                }

                if (data == null)
                {
                    continue;
                }

                found = true;
                changed |= Apply(current, data, cancelToken);
            }

            if (changed && database.Games[current.Id] != null)
            {
                database.Games.Update(current);
            }

            return changed ? MetadataResult.Updated : found ? MetadataResult.NothingNew : MetadataResult.NotFound;
        }

        private bool HasEmptyField(Game game)
        {
            bool Empty(string field, bool isEmpty) => IsFieldEnabled(field) && isEmpty;
            return Empty("Description", game.Description.IsNullOrWhiteSpace())
                || Empty("Genre", !game.GenreIds.HasItems())
                || Empty("Developer", !game.DeveloperIds.HasItems())
                || Empty("Publisher", !game.PublisherIds.HasItems())
                || Empty("Feature", !game.FeatureIds.HasItems())
                || Empty("Tag", !game.TagIds.HasItems())
                || Empty("Series", !game.SeriesIds.HasItems())
                || Empty("AgeRating", !game.AgeRatingIds.HasItems())
                || Empty("ReleaseDate", game.ReleaseDate == null)
                || Empty("CriticScore", game.CriticScore == null)
                || Empty("CommunityScore", game.CommunityScore == null)
                || Empty("CoverImage", game.CoverImage.IsNullOrEmpty())
                || Empty("BackgroundImage", game.BackgroundImage.IsNullOrEmpty())
                || Empty("Icon", game.Icon.IsNullOrEmpty());
        }

        /// <summary>Fills the empty fields of <paramref name="game"/> from <paramref name="data"/>.</summary>
        public bool Apply(Game game, FetchedMetadata data, CancellationToken cancelToken = default)
        {
            var changed = false;
            if (IsFieldEnabled("Description") && game.Description.IsNullOrWhiteSpace() && !data.Description.IsNullOrWhiteSpace())
            {
                game.Description = data.Description.Trim();
                changed = true;
            }

            changed |= IsFieldEnabled("Genre") && FillIds(game.GenreIds, ids => game.GenreIds = ids, database.Genres, data.Genres);
            changed |= IsFieldEnabled("Developer") && FillIds(game.DeveloperIds, ids => game.DeveloperIds = ids, database.Companies, data.Developers);
            changed |= IsFieldEnabled("Publisher") && FillIds(game.PublisherIds, ids => game.PublisherIds = ids, database.Companies, data.Publishers);
            changed |= IsFieldEnabled("Feature") && FillIds(game.FeatureIds, ids => game.FeatureIds = ids, database.Features, data.Features);
            changed |= IsFieldEnabled("Tag") && FillIds(game.TagIds, ids => game.TagIds = ids, database.Tags, data.Tags);
            changed |= IsFieldEnabled("Series") && FillIds(game.SeriesIds, ids => game.SeriesIds = ids, database.Series, data.Series);
            changed |= IsFieldEnabled("AgeRating") && FillIds(game.AgeRatingIds, ids => game.AgeRatingIds = ids, database.AgeRatings, data.AgeRatings);

            if (IsFieldEnabled("ReleaseDate") && game.ReleaseDate == null && data.ReleaseDate != null)
            {
                game.ReleaseDate = data.ReleaseDate;
                changed = true;
            }

            if (IsFieldEnabled("CriticScore") && game.CriticScore == null && data.CriticScore is int critic && critic > 0)
            {
                game.CriticScore = Math.Clamp(critic, 0, 100);
                changed = true;
            }

            if (IsFieldEnabled("CommunityScore") && game.CommunityScore == null && data.CommunityScore is int community && community > 0)
            {
                game.CommunityScore = Math.Clamp(community, 0, 100);
                changed = true;
            }

            if (IsFieldEnabled("Links") && data.Links.Count > 0)
            {
                var links = game.Links?.ToList() ?? new List<Link>();
                var before = links.Count;
                foreach (var link in data.Links)
                {
                    AddLink(links, link.Name, link.Url);
                }

                if (links.Count != before)
                {
                    game.Links = new System.Collections.ObjectModel.ObservableCollection<Link>(links);
                    changed = true;
                }
            }

            changed |= FillImage("CoverImage", game.CoverImage, v => game.CoverImage = v, game, data.CoverUrls, cancelToken);
            changed |= FillImage("BackgroundImage", game.BackgroundImage, v => game.BackgroundImage = v, game, data.BackgroundUrls, cancelToken);
            changed |= FillImage("Icon", game.Icon, v => game.Icon = v, game, data.IconUrls, cancelToken);
            return changed;
        }

        private bool FillImage(string field, string current, Action<string> set, Game game, List<string> urls, CancellationToken cancelToken)
        {
            if (!IsFieldEnabled(field) || !current.IsNullOrEmpty() || urls.Count == 0)
            {
                return false;
            }

            var added = AddImage(game, cancelToken, urls);
            if (added == null)
            {
                return false;
            }

            set(added);
            return true;
        }

        private static bool FillIds<T>(List<Guid> current, Action<List<Guid>> set, IItemCollection<T> collection, IEnumerable<string> names) where T : DatabaseObject
        {
            var list = (names ?? Enumerable.Empty<string>())
                .Select(a => a?.Trim()).Where(a => !a.IsNullOrEmpty())
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (current.HasItems() || list.Count == 0)
            {
                return false;
            }

            set(collection.Add(list).Select(a => a.Id).ToList());
            return true;
        }

        internal static void AddLink(List<Link> links, string name, string url)
        {
            if (url.IsNullOrWhiteSpace())
            {
                return;
            }

            static string Key(string u) => u.Trim().TrimEnd('/').Replace("http://", "https://").Replace("://www.", "://");
            if (!links.Any(a => !a.Url.IsNullOrEmpty() && string.Equals(Key(a.Url), Key(url), StringComparison.OrdinalIgnoreCase)))
            {
                links.Add(new Link(name, url.Trim()));
            }
        }

        private string AddImage(Game game, CancellationToken cancelToken, IEnumerable<string> urls)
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
