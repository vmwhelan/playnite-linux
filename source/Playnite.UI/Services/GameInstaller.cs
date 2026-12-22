using Playnite.Database;
using Playnite.Libraries;
using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite.UI.Services
{
    /// <summary>
    /// Hands installs and uninstalls to the game's launcher (Steam shows its own dialog
    /// and downloads), then watches the launcher's files until the game's state flips
    /// and re-imports the library so the install folder and platform get filled in.
    /// </summary>
    public class GameInstaller
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private readonly GameDatabase database;
        private readonly LibraryImporter importer;
        private readonly ConcurrentDictionary<Guid, CancellationTokenSource> watching = new();

        public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(3);

        /// <summary>(game, installed?) once a watched install or uninstall finishes.</summary>
        public event Action<Game, bool> Finished;
        public event Action<Game, string> Failed;

        public GameInstaller(GameDatabase database, LibraryImporter importer)
        {
            this.database = database;
            this.importer = importer;
            ClearStaleState();
        }

        public bool IsWatching(Guid gameId) => watching.ContainsKey(gameId);

        public bool CanInstall(Game game) => game != null && !IsWatching(game.Id) && importer.CanInstall(game);

        public bool CanUninstall(Game game) => game != null && !IsWatching(game.Id) && !game.IsRunning && !game.IsLaunching && importer.CanUninstall(game);

        public void Install(Game game) => Start(game, install: true);

        public void Uninstall(Game game) => Start(game, install: false);

        /// <summary>Stops waiting; whatever the launcher is doing carries on.</summary>
        public void Cancel(Guid gameId)
        {
            if (watching.TryRemove(gameId, out var cts))
            {
                cts.Cancel();
                SetFlags(gameId, false, false);
            }
        }

        private void Start(Game game, bool install)
        {
            var library = importer.GetLibrary(game);
            if (library == null || (install ? !CanInstall(game) : !CanUninstall(game)))
            {
                return;
            }

            var cts = new CancellationTokenSource();
            if (!watching.TryAdd(game.Id, cts))
            {
                return;
            }

            try
            {
                if (install)
                {
                    library.Install(game);
                }
                else
                {
                    library.Uninstall(game);
                }
            }
            catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
            {
                watching.TryRemove(game.Id, out _);
                logger.Error(e, $"Failed to {(install ? "install" : "uninstall")} {game.Name}");
                Failed?.Invoke(game, e.Message);
                return;
            }

            logger.Info($"{(install ? "Installing" : "Uninstalling")} {game.Name} through {library.Name}");
            SetFlags(game.Id, install, !install);
            _ = Task.Run(() => Watch(game, library, install, cts.Token));
        }

        private async Task Watch(Game game, LocalLibraryPlugin library, bool install, CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    await Task.Delay(PollInterval, token);
                    if (library.IsGameInstalled(game) == install)
                    {
                        break;
                    }

                    if (library is Playnite.Linux.Addons.AddonLibrary addon && addon.WasCancelled(game.Id))
                    {
                        Cancel(game.Id);
                        return;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (!watching.TryRemove(game.Id, out _))
            {
                return; // cancelled meanwhile
            }

            try
            {
                if (library.RescanAfterInstall)
                {
                    importer.ImportLibrary(library.Id);
                }
            }
            catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
            {
                logger.Error(e, $"Failed to update {library.Name} after {game.Name} changed.");
            }

            SetFlags(game.Id, false, false);
            logger.Info($"{game.Name} is now {(install ? "installed" : "uninstalled")}");
            Finished?.Invoke(database.Games[game.Id] ?? game, install);
        }

        private void SetFlags(Guid id, bool installing, bool uninstalling)
        {
            var game = database.Games[id];
            if (game != null && (game.IsInstalling != installing || game.IsUninstalling != uninstalling))
            {
                game.IsInstalling = installing;
                game.IsUninstalling = uninstalling;
                database.Games.Update(game);
            }
        }

        /// <summary>Flags left over from a session that ended while watching.</summary>
        private void ClearStaleState()
        {
            var stale = database.Games.Where(a => a.IsInstalling || a.IsUninstalling).ToList();
            if (stale.Count == 0)
            {
                return;
            }

            using (database.BufferedUpdate())
            {
                foreach (var game in stale)
                {
                    game.IsInstalling = false;
                    game.IsUninstalling = false;
                    database.Games.Update(game);
                }
            }
        }
    }
}
