using Playnite.Database;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading;

namespace Playnite.Libraries
{
    public class LibraryImportResult
    {
        public int Added => AddedGames.Count;
        public List<Game> AddedGames { get; } = new List<Game>();
        public int Uninstalled { get; set; }
        public List<string> Libraries { get; } = new List<string>();
        public List<string> Errors { get; } = new List<string>();
        public List<string> Warnings { get; } = new List<string>();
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

        public IReadOnlyList<LocalLibraryPlugin> Libraries { get; private set; }

        public void RemoveLibraries(IEnumerable<Guid> ids)
        {
            var remove = new HashSet<Guid>(ids);
            Libraries = Libraries.Where(a => !remove.Contains(a.Id)).ToList();
        }

        /// <summary>Adds libraries (add-ons'), after the built-in ones.</summary>
        public void AddLibraries(IEnumerable<LocalLibraryPlugin> added)
        {
            // A new list: an update running meanwhile keeps going over the old one.
            Libraries = Libraries.Concat(added.Where(a => Libraries.All(b => b.Id != a.Id))).ToList();
        }

        /// <summary>Whether a library (by plugin id) takes part in updates; all do by default.</summary>
        public Func<Guid, bool> IsEnabled { get; set; } = _ => true;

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
            yield return new HeroicLibrary(HeroicStore.Epic);
            yield return new HeroicLibrary(HeroicStore.Gog);
            yield return new HeroicLibrary(HeroicStore.Amazon);
            yield return new HeroicLibrary(HeroicStore.Sideload);
            yield return new ItchLibrary();
            yield return new BottlesLibrary();
        }

        public LibraryImportResult ImportAll(CancellationToken cancelToken = default)
        {
            var result = new LibraryImportResult();
            foreach (var library in Libraries)
            {
                if (!IsEnabled(library.Id))
                {
                    logger.Info($"{library.Name} import is turned off, skipping.");
                    continue;
                }

                if (!library.IsAvailable)
                {
                    logger.Info($"{library.Name} not found, skipping import.");
                    continue;
                }

                try
                {
                    result.AddedGames.AddRange(Import(library, cancelToken));
                    result.Uninstalled += MarkMissingUninstalled(library);
                    FillMissingPlatforms(library);
                    FillMissingIcons(library);
                    result.Warnings.AddRange(library.ScanWarnings);
                    result.Libraries.Add(library.Name);
                    logger.Info($"Imported {library.LastScan.Count} games from {library.Name}.");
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

            if (IncludeEmulated && database.GameScanners.Any(a => a.InGlobalUpdate))
            {
                var errors = new List<string>();
                result.AddedGames.AddRange(Playnite.Linux.EmulatedImport.UpdateAll(database, cancelToken, errors));
                result.Errors.AddRange(errors.Select(a => $"Emulated folder {a}"));
                result.Libraries.Add("Emulated folders");
            }

            return result;
        }

        /// <summary>Whether updates also scan the emulated folders included in bulk updates (upstream: Update Game Library › Update All).</summary>
        public bool IncludeEmulated { get; set; } = true;

        private List<Game> Import(LocalLibraryPlugin library, CancellationToken cancelToken) =>
            library is Playnite.Linux.Addons.AddonLibrary { HasCustomImport: true } addon
                ? addon.ImportCustom(cancelToken)
                : database.ImportGames(library, cancelToken, playtimeMode());

        private int MarkMissingUninstalled(LocalLibraryPlugin library)
        {
            if (!library.MarksMissingUninstalled)
            {
                return 0;
            }

            var present = new HashSet<string>(library.LastScan.Where(a => a.IsInstalled).Select(a => a.GameId));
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

        /// <summary>
        /// Games added before they were installed (owned, from an online list) have no
        /// platform; take it from the scan once they are installed. Upstream's import
        /// only updates install state and folder on existing games.
        /// </summary>
        private void FillMissingPlatforms(LocalLibraryPlugin library)
        {
            var scanned = library.LastScan.Where(a => a.IsInstalled && a.Platforms?.Count > 0).ToDictionary(a => a.GameId, a => a);
            using (database.BufferedUpdate())
            {
                foreach (var game in database.Games.Where(a => a.PluginId == library.Id && !a.PlatformIds.HasItems() && scanned.ContainsKey(a.GameId)).ToList())
                {
                    game.PlatformIds = database.Platforms.Add(scanned[game.GameId].Platforms.ToList()).Select(a => a.Id).ToList();
                    database.Games.Update(game);
                }
            }
        }

        /// <summary>
        /// Gives library games the launcher's icon when they have none, or when an earlier
        /// version stored a logo (a wide banner image) as the icon.
        /// </summary>
        private void FillMissingIcons(LocalLibraryPlugin library)
        {
            var scanned = library.LastScan
                .Where(a => a.Icon?.Path is string path && File.Exists(path))
                .GroupBy(a => a.GameId).ToDictionary(a => a.Key, a => a.First().Icon.Path);
            if (scanned.Count == 0)
            {
                return;
            }

            using (database.BufferedUpdate())
            {
                foreach (var game in database.Games.Where(a => a.PluginId == library.Id && scanned.ContainsKey(a.GameId)).ToList())
                {
                    if (!game.Icon.IsNullOrEmpty() && !IsLogoSized(database.GetFullFilePath(game.Icon)))
                    {
                        continue;
                    }

                    var added = database.AddFile(scanned[game.GameId], game.Id, true, CancellationToken.None);
                    if (added.IsNullOrEmpty())
                    {
                        continue;
                    }

                    if (!game.Icon.IsNullOrEmpty())
                    {
                        database.RemoveFile(game.Icon);
                    }

                    game.Icon = added;
                    database.Games.Update(game);
                }
            }
        }

        /// <summary>A PNG wider than 256 px and wider than tall: a logo, not an icon.</summary>
        public static bool IsLogoSized(string path)
        {
            try
            {
                if (path == null || !File.Exists(path))
                {
                    return false;
                }

                var header = new byte[24];
                using (var stream = File.OpenRead(path))
                {
                    if (stream.Read(header, 0, 24) < 24)
                    {
                        return false;
                    }
                }

                if (header[1] != 'P' || header[2] != 'N' || header[3] != 'G')
                {
                    return false;
                }

                var width = (header[16] << 24) | (header[17] << 16) | (header[18] << 8) | header[19];
                var height = (header[20] << 24) | (header[21] << 16) | (header[22] << 8) | header[23];
                return width > 256 && width > height;
            }
            catch (IOException)
            {
                return false;
            }
        }

        /// <summary>Re-scans the one library a game belongs to (after it was installed or removed).</summary>
        public LibraryImportResult ImportLibrary(Guid pluginId, CancellationToken cancelToken = default)
        {
            var result = new LibraryImportResult();
            var library = Libraries.FirstOrDefault(a => a.Id == pluginId);
            if (library == null || !library.IsAvailable)
            {
                return result;
            }

            result.AddedGames.AddRange(Import(library, cancelToken));
            result.Uninstalled += MarkMissingUninstalled(library);
            FillMissingPlatforms(library);
            FillMissingIcons(library);
            result.Libraries.Add(library.Name);
            return result;
        }

        public LocalLibraryPlugin GetLibrary(Game game) => game == null ? null : Libraries.FirstOrDefault(a => a.Id == game.PluginId);

        public bool CanInstall(Game game) => GetLibrary(game)?.CanInstall(game) == true;

        public bool CanUninstall(Game game) => GetLibrary(game)?.CanUninstall(game) == true;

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
