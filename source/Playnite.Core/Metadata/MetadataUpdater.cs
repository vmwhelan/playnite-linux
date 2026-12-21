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
        /// <summary>The game's name at the source (the editor's "Name"; batch downloads only use it when the Name field is on).</summary>
        public string Name { get; set; }
        public string Description { get; set; }
        /// <summary>Platforms as upstream's platform ids where known (MetadataSpecProperty), else names.</summary>
        public List<MetadataProperty> Platforms { get; set; } = new();
        public List<MetadataProperty> Regions { get; set; } = new();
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

        /// <summary>Games at the source matching a search (the editor's "Select Item" list).</summary>
        List<MetadataSearchResult> Search(string query, CancellationToken cancelToken) => new();

        /// <summary>The metadata of one search result.</summary>
        FetchedMetadata FetchResult(MetadataSearchResult result, CancellationToken cancelToken) => null;

        /// <summary>The result id the automatic match would pick for a game (shown first in the search); null if none.</summary>
        string FindMatchId(Game game, CancellationToken cancelToken) => null;
    }

    /// <summary>One game in a source's search results.</summary>
    public class MetadataSearchResult
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public int? Year { get; set; }
        public List<string> Platforms { get; set; } = new();
        public List<string> Developers { get; set; } = new();

        /// <summary>Upstream's title line: "Grand Theft Auto IV (2008)".</summary>
        public string Title => Year == null ? Name : $"{Name} ({Year})";

        /// <summary>Upstream's second line: "PC (Microsoft Windows), PlayStation 3 - Rockstar North".</summary>
        public string Details
        {
            get
            {
                var platforms = string.Join(", ", Platforms);
                var developers = string.Join(", ", Developers);
                return platforms.Length > 0 && developers.Length > 0 ? $"{platforms} - {developers}" : platforms + developers;
            }
        }
    }

    /// <summary>Maps source values to upstream's platform and region ids (Emulation definitions, which carry IGDB ids).</summary>
    public static class MetadataIds
    {
        public static MetadataProperty PlatformFromIgdb(long igdbId, string name)
        {
            var spec = Playnite.Emulators.Emulation.Platforms.FirstOrDefault(a => a.IgdbId == (ulong)igdbId);
            return spec != null ? new MetadataSpecProperty(spec.Id) : name.IsNullOrWhiteSpace() ? null : new MetadataNameProperty(name.Trim());
        }

        public static MetadataProperty RegionFromIgdb(long igdbId)
        {
            var spec = Playnite.Emulators.Emulation.Regions.FirstOrDefault(a => a.IgdbId == (ulong)igdbId);
            return spec == null ? null : new MetadataSpecProperty(spec.Id);
        }

        private static readonly HashSet<string> pcPlatforms = new(StringComparer.Ordinal) { "pc_windows", "pc_linux", "macintosh", "pc_dos" };

        /// <summary>
        /// What a game runs on, to pick its platform from a source's list (sources list every platform a
        /// game was released on). Emulated: the platforms its emulator profiles run. Pc: a library or
        /// program game. Neither: unknown (a blank game).
        /// </summary>
        public sealed class PlatformHint
        {
            public HashSet<string> Emulated { get; init; }
            public string Pc { get; init; }
        }

        public static PlatformHint HintFor(Guid pluginId, IEnumerable<GameAction> actions, GameDatabase database)
        {
            var list = actions?.Where(a => a != null).ToList() ?? new List<GameAction>();
            var emulated = list.Where(a => a.Type == GameActionType.Emulator).ToList();
            if (emulated.Count > 0)
            {
                var platforms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var action in emulated)
                {
                    var emulator = database.Emulators[action.EmulatorId];
                    var profiles = emulator?.CustomProfiles?.Where(p => action.EmulatorProfileId == null || p.Id == action.EmulatorProfileId)
                        ?? Enumerable.Empty<CustomEmulatorProfile>();
                    foreach (var platform in profiles.SelectMany(p => p.Platforms ?? new List<Guid>()).Select(id => database.Platforms[id]).Where(p => p != null))
                    {
                        platforms.Add(platform.Name);
                        if (!platform.SpecificationId.IsNullOrEmpty())
                        {
                            platforms.Add(platform.SpecificationId);
                        }
                    }
                }

                return new PlatformHint { Emulated = platforms };
            }

            var program = list.FirstOrDefault(a => a.Type == GameActionType.File && !a.Path.IsNullOrWhiteSpace());
            if (program != null)
            {
                return new PlatformHint { Pc = Playnite.Linux.WindowsCompat.IsWindowsProgram(program.Path) ? "pc_windows" : "pc_linux" };
            }

            // Library games (Steam, Heroic, Lutris, itch) are PC games; upstream's libraries mark them PC (Windows).
            return new PlatformHint { Pc = pluginId != Guid.Empty ? "pc_windows" : null };
        }

        /// <summary>
        /// The platforms to give a game from a source's list: the one it actually runs on, not every
        /// release (a source lists Grand Theft Auto for PC, DOS, PlayStation and more). Empty when it can't tell.
        /// </summary>
        public static List<MetadataProperty> ChoosePlatforms(IReadOnlyCollection<MetadataProperty> found, PlatformHint hint)
        {
            var none = new List<MetadataProperty>();
            if (found == null || found.Count == 0)
            {
                return none;
            }

            string Key(MetadataProperty p) => p is MetadataSpecProperty spec ? spec.Id : NameOf(p);
            if (hint?.Emulated != null)
            {
                return found.Where(p => hint.Emulated.Contains(Key(p)) || hint.Emulated.Contains(NameOf(p))).ToList();
            }

            if (hint?.Pc == null)
            {
                return found.Count == 1 ? found.ToList() : none;
            }

            var pcs = found.Where(p => pcPlatforms.Contains(Key(p))).ToList();
            if (pcs.Count == 0)
            {
                return none;
            }

            var matching = pcs.FirstOrDefault(p => Key(p) == hint.Pc);
            if (matching != null)
            {
                return new List<MetadataProperty> { matching };
            }

            return pcs.Count == 1 ? pcs : new List<MetadataProperty> { new MetadataSpecProperty(hint.Pc) };
        }

        /// <summary>A display name for a platform or region value.</summary>
        public static string NameOf(MetadataProperty property, bool region = false) => property switch
        {
            MetadataSpecProperty spec => (region
                ? Playnite.Emulators.Emulation.GetRegion(spec.Id)?.Name
                : Playnite.Emulators.Emulation.GetPlatform(spec.Id)?.Name) ?? spec.Id,
            MetadataNameProperty named => named.Name,
            _ => property?.ToString()
        };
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
        public Func<string, byte[]> GetBytes { get; set; } = DownloadBytes;

        public static byte[] DownloadBytes(string url)
        {
            using var response = SharedClient.GetAsync(url).GetAwaiter().GetResult();
            return response.IsSuccessStatusCode ? response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult() : null;
        }

        /// <summary>Which fields to fill, by upstream's metadata field names.</summary>
        public Func<string, bool> IsFieldEnabled { get; set; } = _ => true;

        /// <summary>When set, gives the sources for each update (settings can change between them).</summary>
        public Func<IEnumerable<IMetadataSource>> SourceProvider { get; set; }

        private List<IMetadataSource> CurrentSources => SourceProvider?.Invoke()?.ToList() ?? Sources;

        public bool HasReadySource => CurrentSources.Any(a => a.IsReady);

        /// <summary>The sources in priority order, set up or not (the editor's source menu).</summary>
        public IReadOnlyList<IMetadataSource> AllSources => CurrentSources;

        /// <summary>Downloads metadata for one game and fills its empty fields.</summary>
        public MetadataResult Update(Game game, CancellationToken cancelToken = default) => Update(game, null, cancelToken);

        /// <summary>As <see cref="Update(Game, CancellationToken)"/>, noting which sources were asked and which had the game.</summary>
        public MetadataResult Update(Game game, MetadataReport report, CancellationToken cancelToken = default)
        {
            var found = false;
            var changed = false;
            var current = database.Games[game.Id] ?? game;

            // No source knows install sizes; an installed game's folder gives it, as upstream's library plugins do.
            if (IsFieldEnabled("InstallSize") && current.InstallSize == null && current.IsInstalled
                && !current.InstallDirectory.IsNullOrWhiteSpace() && Directory.Exists(current.InstallDirectory))
            {
                var size = Playnite.Linux.InstallSize.Calculate(current.InstallDirectory, cancelToken);
                if (size > 0)
                {
                    current.InstallSize = size;
                    changed = true;
                }
            }

            foreach (var source in CurrentSources.Where(a => a.IsReady))
            {
                cancelToken.ThrowIfCancellationRequested();
                if (!HasEmptyField(current))
                {
                    break;
                }

                FetchedMetadata data;
                report?.Asked.Add(source.Name);
                try
                {
                    data = source.Fetch(current, cancelToken);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    logger.Error(e, $"{source.Name} metadata failed for {current.Name}");
                    report?.Failed.Add(source.Name);
                    continue;
                }

                if (data == null)
                {
                    logger.Info($"{source.Name}: no match for {current.Name}");
                    continue;
                }

                found = true;
                if (Apply(current, data, cancelToken))
                {
                    changed = true;
                    report?.Filled.Add(source.Name);
                }
                else
                {
                    report?.Found.Add(source.Name);
                }
            }

            if (changed && database.Games[current.Id] != null)
            {
                database.Games.Update(current);
            }

            return changed ? MetadataResult.Updated : found ? MetadataResult.NothingNew : MetadataResult.NotFound;
        }

        /// <summary>Which sources a download asked, and what each did.</summary>
        public sealed class MetadataReport
        {
            public List<string> Asked { get; } = new();
            public List<string> Filled { get; } = new();
            public List<string> Found { get; } = new();
            public List<string> Failed { get; } = new();
        }

        /// <summary>
        /// What each ready source has for a game, in source order, without changing it
        /// (the game editor fills its form from this).
        /// </summary>
        public List<FetchedMetadata> FetchAll(Game game, CancellationToken cancelToken = default)
        {
            var results = new List<FetchedMetadata>();
            foreach (var source in CurrentSources.Where(a => a.IsReady))
            {
                cancelToken.ThrowIfCancellationRequested();
                try
                {
                    if (source.Fetch(game, cancelToken) is FetchedMetadata data)
                    {
                        results.Add(data);
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    logger.Error(e, $"{source.Name} metadata failed for {game.Name}");
                }
            }

            return results;
        }

        private bool HasEmptyField(Game game)
        {
            bool Empty(string field, bool isEmpty) => IsFieldEnabled(field) && isEmpty;
            return Empty("Description", game.Description.IsNullOrWhiteSpace())
                || Empty("Platform", !game.PlatformIds.HasItems())
                || Empty("Region", !game.RegionIds.HasItems())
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

            if (IsFieldEnabled("Name") && game.Name.IsNullOrWhiteSpace() && !data.Name.IsNullOrWhiteSpace())
            {
                // Like every other field here, only an empty name is filled: renaming is done per game in the editor.
                game.Name = data.Name.Trim();
                changed = true;
            }

            if (IsFieldEnabled("Platform") && !game.PlatformIds.HasItems() && data.Platforms.Count > 0)
            {
                var platforms = MetadataIds.ChoosePlatforms(data.Platforms, MetadataIds.HintFor(game.PluginId, game.GameActions, database));
                if (platforms.Count > 0)
                {
                    game.PlatformIds = database.Platforms.Add(platforms).Select(a => a.Id).Distinct().ToList();
                    changed = true;
                }
            }

            // A source's regions are every region the game was released in; only a single one says which copy this is.
            if (IsFieldEnabled("Region") && !game.RegionIds.HasItems() && data.Regions.Count == 1)
            {
                game.RegionIds = database.Regions.Add(data.Regions).Select(a => a.Id).Distinct().ToList();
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
