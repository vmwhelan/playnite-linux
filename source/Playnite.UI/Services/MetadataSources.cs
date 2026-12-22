using Playnite.Database;
using Playnite.Metadata;
using Playnite.UI.ViewModels;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Playnite.UI.Services
{
    /// <summary>The metadata sources, ordered and switched on or off by Settings › Metadata.</summary>
    public class MetadataSources
    {
        private readonly Func<PlayniteSettings> settings;

        public SteamStoreMetadata Steam { get; }
        public IgdbMetadata Igdb { get; }
        public LaunchBoxMetadata LaunchBox { get; }
        public SteamGridDbMetadata SteamGridDb { get; }
        public IReadOnlyList<IMetadataSource> All { get; }

        public MetadataSources(GameDatabase database, Func<PlayniteSettings> settings, string launchBoxDatabase = null, IEnumerable<IMetadataSource> extra = null)
        {
            this.settings = settings;
            Steam = new SteamStoreMetadata(database);
            Igdb = new IgdbMetadata(() => settings().Linux.IgdbClientId, () => settings().Linux.IgdbClientSecret);
            LaunchBox = new LaunchBoxMetadata(launchBoxDatabase ?? DefaultLaunchBoxPath, database);
            SteamGridDb = new SteamGridDbMetadata(() => settings().Linux.SteamGridDbApiKey);
            // Add-ons' sources after the built-in ones.
            All = new IMetadataSource[] { Steam, Igdb, LaunchBox, SteamGridDb }.Concat(extra ?? Enumerable.Empty<IMetadataSource>()).ToList();
        }

        public static string DefaultLaunchBoxPath => Path.Combine(PlaynitePaths.DataCachePath, "LaunchBox", "metadata.db");

        /// <summary>All sources, in the user's order (sources missing from the order go last).</summary>
        public IReadOnlyList<IMetadataSource> InOrder()
        {
            var order = settings().Linux.MetadataSourceOrder ?? new List<string>();
            return All.OrderBy(a => order.IndexOf(a.Id) is int i && i >= 0 ? i : int.MaxValue).ToList();
        }

        public bool IsEnabled(IMetadataSource source) => settings().Linux.DisabledMetadataSources?.Contains(source.Id) != true;

        /// <summary>The sources a download uses: switched on, in order.</summary>
        public IEnumerable<IMetadataSource> Active() => InOrder().Where(IsEnabled);

        public MetadataUpdater CreateUpdater(GameDatabase database) => new MetadataUpdater(database)
        {
            SourceProvider = Active,
            IsFieldEnabled = field => SettingsViewModel.IsMetadataFieldEnabled(settings(), field)
        };
    }
}
