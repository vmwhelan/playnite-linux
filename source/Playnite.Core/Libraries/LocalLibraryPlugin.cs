using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Playnite.Libraries
{
    /// <summary>
    /// A built-in library that reads installed games from another launcher's local
    /// files. Only installed games are visible this way, so a game that is in the
    /// database but missing from a scan has been uninstalled (see LibraryImporter).
    /// </summary>
    public abstract class LocalLibraryPlugin : LibraryPlugin
    {
        protected LocalLibraryPlugin() : base(null)
        {
        }

        /// <summary>Whether the launcher was found on this system.</summary>
        public abstract bool IsAvailable { get; }

        /// <summary>Result of the latest GetGames call.</summary>
        public IReadOnlyList<GameMetadata> LastScan { get; private set; } = Array.Empty<GameMetadata>();

        public sealed override IEnumerable<GameMetadata> GetGames(LibraryGetGamesArgs args)
        {
            LastScan = IsAvailable ? Scan(args?.CancelToken ?? default).ToList() : new List<GameMetadata>();
            return LastScan;
        }

        protected abstract IEnumerable<GameMetadata> Scan(System.Threading.CancellationToken cancelToken);

        /// <summary>How to start an installed game of this library.</summary>
        public abstract AutomaticPlayController GetPlayController(Game game);

        public sealed override IEnumerable<PlayController> GetPlayActions(GetPlayActionsArgs args)
        {
            if (args?.Game?.PluginId != Id || !args.Game.IsInstalled)
            {
                yield break;
            }

            var controller = GetPlayController(args.Game);
            if (controller != null)
            {
                yield return controller;
            }
        }

        protected static MetadataFile FileOrNull(string path)
        {
            return !path.IsNullOrEmpty() && System.IO.File.Exists(path) ? new MetadataFile(path) : null;
        }
    }
}
