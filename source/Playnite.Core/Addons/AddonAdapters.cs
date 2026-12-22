using Playnite.Common;
using Playnite.Libraries;
using Playnite.Metadata;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Playnite.Linux.Addons
{
    /// <summary>
    /// An add-on's library plugin as one of Playnite's libraries: it's updated with the others, and installs and
    /// uninstalls through the add-on's controllers. Its games start through the add-on's play controllers
    /// (see <see cref="PlayControllers"/>).
    /// </summary>
    public sealed class AddonLibrary : LocalLibraryPlugin
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private readonly ConcurrentDictionary<Guid, bool> finished = new();
        private readonly ConcurrentDictionary<Guid, bool> cancelled = new();

        public LibraryPlugin Plugin { get; }

        /// <summary>Applies a change to a game in the library (the database), from the add-on's controllers.</summary>
        public Action<Guid, Action<Game>> UpdateGame { get; set; }

        public AddonLibrary(LibraryPlugin plugin)
        {
            Plugin = plugin;
        }

        public override Guid Id => Plugin.Id;
        public override string Name => Plugin.Name;
        public override bool IsAvailable => true;
        public override bool CanOpenClient => Plugin.Client != null;
        public override void OpenClient() => Plugin.Client.Open();
        public override bool CanShutdownClient => Plugin.Client != null && Plugin.Properties?.CanShutdownClient == true;
        public override void ShutdownClient() => Plugin.Client.Shutdown();

        /// <summary>Upstream leaves games an add-on doesn't list alone, and the add-on reports installs itself.</summary>
        public override bool MarksMissingUninstalled => false;
        public override bool RescanAfterInstall => false;

        /// <summary>The add-on adds its games itself (LibraryPluginProperties.HasCustomizedGameImport).</summary>
        public bool HasCustomImport => Plugin.Properties?.HasCustomizedGameImport == true;

        public List<Game> ImportCustom(CancellationToken cancelToken) =>
            Plugin.ImportGames(new LibraryImportGamesArgs { CancelToken = cancelToken })?.ToList() ?? new List<Game>();

        protected override IEnumerable<GameMetadata> Scan(CancellationToken cancelToken) =>
            Plugin.GetGames(new LibraryGetGamesArgs { CancelToken = cancelToken })?.ToList() ?? new List<GameMetadata>();

        public override AutomaticPlayController GetPlayController(Game game) => null;

        /// <summary>The add-on's ways to start a game (usually one).</summary>
        public List<PlayController> PlayControllers(Game game) => Controllers(Plugin, game);

        public static List<PlayController> Controllers(Plugin plugin, Game game)
        {
            var list = plugin.GetPlayActions(new GetPlayActionsArgs { Game = game })?.Where(a => a != null).ToList() ?? new List<PlayController>();
            list.ForEach(EnsureContext);
            return list;
        }

        /// <summary>Controllers post their events through the context they were made on; off the UI thread there is none.</summary>
        public static void EnsureContext(ControllerBase controller)
        {
            controller.execContext ??= SynchronizationContext.Current ?? new SynchronizationContext();
        }

        public override bool CanInstall(Game game) => game != null && !game.IsInstalled;

        public override bool CanUninstall(Game game) => game != null && game.IsInstalled;

        /// <summary>Set while an install or uninstall the add-on was asked for is under way: whether it's done.</summary>
        public override bool? IsGameInstalled(Game game) =>
            finished.TryGetValue(game.Id, out var installed) ? installed : null;

        /// <summary>The add-on reported that the install was called off.</summary>
        public bool WasCancelled(Guid gameId) => cancelled.TryRemove(gameId, out _);

        public override void Install(Game game)
        {
            finished.TryRemove(game.Id, out _);
            cancelled.TryRemove(game.Id, out _);
            var controller = Plugin.GetInstallActions(new GetInstallActionsArgs { Game = game })?.FirstOrDefault(a => a != null)
                ?? throw new NotSupportedException($"{Name} has no way to install {game.Name}.");
            EnsureContext(controller);
            controller.Installed += (_, args) =>
            {
                var data = args?.InstalledInfo;
                UpdateGame?.Invoke(game.Id, g =>
                {
                    g.IsInstalled = true;
                    if (data != null)
                    {
                        if (!data.InstallDirectory.IsNullOrEmpty())
                        {
                            g.InstallDirectory = data.InstallDirectory;
                        }

                        if (data.Roms.HasItems())
                        {
                            g.Roms = new System.Collections.ObjectModel.ObservableCollection<GameRom>(data.Roms);
                        }
                    }
                });
                finished[game.Id] = true;
                controller.Dispose();
            };
            controller.InstallCancelled += (_, _) =>
            {
                logger.Info($"{Name} called off installing {game.Name}.");
                cancelled[game.Id] = true;
                controller.Dispose();
            };
            controller.Install(new InstallActionArgs());
        }

        public override void Uninstall(Game game)
        {
            finished.TryRemove(game.Id, out _);
            var controller = Plugin.GetUninstallActions(new GetUninstallActionsArgs { Game = game })?.FirstOrDefault(a => a != null)
                ?? throw new NotSupportedException($"{Name} has no way to uninstall {game.Name}.");
            EnsureContext(controller);
            controller.Uninstalled += (_, _) =>
            {
                UpdateGame?.Invoke(game.Id, g => g.IsInstalled = false);
                finished[game.Id] = false;
                controller.Dispose();
            };
            controller.Uninstall(new UninstallActionArgs());
        }
    }

    /// <summary>An add-on's metadata plugin as a metadata source (Settings › Metadata orders and switches it).</summary>
    public sealed class AddonMetadataSource : IMetadataSource
    {
        public MetadataPlugin Plugin { get; }

        public AddonMetadataSource(MetadataPlugin plugin)
        {
            Plugin = plugin;
        }

        public string Id => "addon:" + Plugin.Id;
        public string Name => Plugin.Name;
        public bool IsReady => true;

        public FetchedMetadata Fetch(Game game, CancellationToken cancelToken)
        {
            using var provider = Plugin.GetMetadataProvider(new MetadataRequestOptions(game, true));
            if (provider == null)
            {
                return null;
            }

            var fields = new HashSet<MetadataField>(provider.AvailableFields ?? new List<MetadataField>());
            var args = new GetMetadataFieldArgs { CancelToken = cancelToken };
            var data = new FetchedMetadata();
            var found = false;

            T Get<T>(MetadataField field, Func<GetMetadataFieldArgs, T> get)
            {
                if (!fields.Contains(field))
                {
                    return default;
                }

                cancelToken.ThrowIfCancellationRequested();
                var value = get(args);
                found |= value != null && !(value is string s && s.IsNullOrWhiteSpace());
                return value;
            }

            data.Name = Get(MetadataField.Name, provider.GetName);
            data.Description = Get(MetadataField.Description, provider.GetDescription);
            data.Genres = Names(Get(MetadataField.Genres, provider.GetGenres));
            data.Developers = Names(Get(MetadataField.Developers, provider.GetDevelopers));
            data.Publishers = Names(Get(MetadataField.Publishers, provider.GetPublishers));
            data.Tags = Names(Get(MetadataField.Tags, provider.GetTags));
            data.Features = Names(Get(MetadataField.Features, provider.GetFeatures));
            data.Series = Names(Get(MetadataField.Series, provider.GetSeries));
            data.AgeRatings = Names(Get(MetadataField.AgeRating, provider.GetAgeRatings));
            data.Platforms = Get(MetadataField.Platform, provider.GetPlatforms)?.Where(a => a != null).ToList() ?? new List<MetadataProperty>();
            data.Regions = Get(MetadataField.Region, provider.GetRegions)?.Where(a => a != null).ToList() ?? new List<MetadataProperty>();
            data.ReleaseDate = Get(MetadataField.ReleaseDate, provider.GetReleaseDate);
            data.CriticScore = Get(MetadataField.CriticScore, provider.GetCriticScore);
            data.CommunityScore = Get(MetadataField.CommunityScore, provider.GetCommunityScore);
            data.Links = Get(MetadataField.Links, provider.GetLinks)?.Where(a => a != null).ToList() ?? new List<Link>();
            data.CoverUrls = Urls(Get(MetadataField.CoverImage, provider.GetCoverImage));
            data.BackgroundUrls = Urls(Get(MetadataField.BackgroundImage, provider.GetBackgroundImage));
            data.IconUrls = Urls(Get(MetadataField.Icon, provider.GetIcon));
            return found ? data : null;
        }

        private static List<string> Names(IEnumerable<MetadataProperty> properties) =>
            properties?.Select(a => a switch
            {
                MetadataNameProperty name => name.Name,
                MetadataSpecProperty spec => spec.Id,
                _ => a?.ToString()
            }).Where(a => !a.IsNullOrWhiteSpace()).Distinct().ToList() ?? new List<string>();

        /// <summary>An image as something the metadata download can read: its URL, or a file (written out when the add-on gave bytes).</summary>
        public static List<string> Urls(MetadataFile file)
        {
            if (file == null)
            {
                return new List<string>();
            }

            if (!file.Path.IsNullOrEmpty())
            {
                if (Uri.TryCreate(file.Path, UriKind.Absolute, out var uri) && !uri.IsFile)
                {
                    return new List<string> { file.Path };
                }

                if (File.Exists(file.Path))
                {
                    return new List<string> { new Uri(Path.GetFullPath(file.Path)).AbsoluteUri };
                }
            }

            if (file.Content?.Length > 0)
            {
                Directory.CreateDirectory(PlaynitePaths.TempPath);
                var extension = Path.GetExtension(file.FileName ?? string.Empty);
                var temp = Path.Combine(PlaynitePaths.TempPath, Guid.NewGuid() + (extension.IsNullOrEmpty() ? ".png" : extension));
                File.WriteAllBytes(temp, file.Content);
                return new List<string> { new Uri(temp).AbsoluteUri };
            }

            return new List<string>();
        }
    }
}
