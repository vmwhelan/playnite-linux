using Playnite.Database;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Playnite.Libraries
{
    public class LibraryImportResult
    {
        public int Added { get; set; }
        public int Uninstalled { get; set; }
        public List<string> Libraries { get; } = new List<string>();
        public List<string> Errors { get; } = new List<string>();
    }

    /// <summary>
    /// Runs the built-in libraries through upstream's import (new games added,
    /// install state, folder and play time updated) and marks games that
    /// disappeared from a scan as uninstalled.
    /// </summary>
    public class LibraryImporter
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private readonly GameDatabase database;
        private readonly Func<PlaytimeImportMode> playtimeMode;

        public IReadOnlyList<LocalLibraryPlugin> Libraries { get; }

        public LibraryImporter(GameDatabase database, IEnumerable<LocalLibraryPlugin> libraries, Func<PlaytimeImportMode> playtimeMode)
        {
            this.database = database;
            this.playtimeMode = playtimeMode;
            Libraries = libraries.ToList();
        }

        public static IEnumerable<LocalLibraryPlugin> CreateDefaultLibraries()
        {
            yield return new SteamLibrary();
            yield return new LutrisLibrary();
        }

        public LibraryImportResult ImportAll(CancellationToken cancelToken = default)
        {
            var result = new LibraryImportResult();
            foreach (var library in Libraries)
            {
                if (!library.IsAvailable)
                {
                    logger.Info($"{library.Name} not found, skipping import.");
                    continue;
                }

                try
                {
                    result.Added += database.ImportGames(library, cancelToken, playtimeMode()).Count;
                    result.Uninstalled += MarkMissingUninstalled(library);
                    result.Libraries.Add(library.Name);
                    logger.Info($"Imported {library.LastScan.Count} installed games from {library.Name}.");
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
                {
                    logger.Error(e, $"Failed to import games from {library.Name}.");
                    result.Errors.Add($"{library.Name}: {e.Message}");
                }
            }

            return result;
        }

        private int MarkMissingUninstalled(LocalLibraryPlugin library)
        {
            var present = new HashSet<string>(library.LastScan.Select(a => a.GameId));
            var count = 0;
            using (database.BufferedUpdate())
            {
                foreach (var game in database.Games.Where(a => a.PluginId == library.Id && a.IsInstalled && !a.OverrideInstallState && !present.Contains(a.GameId)).ToList())
                {
                    game.IsInstalled = false;
                    database.Games.Update(game);
                    count++;
                }
            }

            return count;
        }

        /// <summary>The library play controller for a game with no play action of its own.</summary>
        public AutomaticPlayController GetPlayController(Game game)
        {
            var library = Libraries.FirstOrDefault(a => a.Id == game.PluginId);
            if (library == null || !game.IncludeLibraryPluginAction || !game.IsInstalled)
            {
                return null;
            }

            return library.GetPlayController(game);
        }
    }
}
