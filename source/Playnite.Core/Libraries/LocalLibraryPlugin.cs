using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Playnite.Libraries
{
    /// <summary>
    /// A built-in library that reads games from another launcher's local files. A game
    /// in the database that a scan no longer reports as installed has been uninstalled
    /// (see LibraryImporter). Installing and uninstalling are handed to the launcher.
    /// </summary>
    public abstract class LocalLibraryPlugin : LibraryPlugin
    {
        protected LocalLibraryPlugin() : base(null)
        {
        }

        /// <summary>Whether the launcher was found on this system.</summary>
        public abstract bool IsAvailable { get; }

        /// <summary>The program the games come through, when it isn't the library itself (e.g. Heroic for Epic).</summary>
        public virtual string Launcher => Name;

        /// <summary>Result of the latest GetGames call.</summary>
        public IReadOnlyList<GameMetadata> LastScan { get; private set; } = Array.Empty<GameMetadata>();

        /// <summary>Problems the latest scan worked around (e.g. an online list that failed).</summary>
        public IReadOnlyList<string> ScanWarnings => scanWarnings;
        private readonly List<string> scanWarnings = new List<string>();

        public sealed override IEnumerable<GameMetadata> GetGames(LibraryGetGamesArgs args)
        {
            scanWarnings.Clear();
            LastScan = IsAvailable ? Scan(args?.CancelToken ?? default).ToList() : new List<GameMetadata>();
            return LastScan;
        }

        protected void AddScanWarning(string message) => scanWarnings.Add(message);

        /// <summary>Whether the launcher can install this (not installed) game.</summary>
        public virtual bool CanInstall(Game game) => false;

        /// <summary>Asks the launcher to install the game; returns once the request is handed over.</summary>
        public virtual void Install(Game game) => throw new NotSupportedException($"{Name} can't install games.");

        public virtual bool CanUninstall(Game game) => false;

        public virtual void Uninstall(Game game) => throw new NotSupportedException($"{Name} can't uninstall games.");

        /// <summary>
        /// Whether the launcher has the game fully installed right now, read straight from its
        /// files; used to notice when an install or uninstall finishes. Null if unknown.
        /// </summary>
        public virtual bool? IsGameInstalled(Game game) => null;

        /// <summary>Whether Playnite can close this launcher's client (upstream's "auto close clients").</summary>
        public virtual bool CanShutdownClient => false;

        /// <summary>Whether an update marks the library's installed games it no longer finds as uninstalled.</summary>
        public virtual bool MarksMissingUninstalled => true;

        /// <summary>Whether the library is scanned again once a game it installs or uninstalls is done.</summary>
        public virtual bool RescanAfterInstall => true;

        /// <summary>Upstream's main menu › Open Client: shows the launcher.</summary>
        public virtual bool CanOpenClient => false;

        public virtual void OpenClient() => throw new NotSupportedException($"{Name} has no client to open.");

        public virtual void ShutdownClient()
        {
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
