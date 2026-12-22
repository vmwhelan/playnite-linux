using Playnite.Common;
using Playnite.Database;
using Playnite.Emulators;
using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Playnite.Linux
{
    /// <summary>
    /// Emulated games: upstream's ROM scan (GameScanner) for scan configurations, then the import as in
    /// upstream's Emulated Game window, plus artwork ES-DE downloaded for the ROMs.
    /// </summary>
    public static class EmulatedImport
    {
        /// <summary>
        /// Upstream's "Add file(s) to exclusion list" / "Add folder(s) to exclusion list" in the Emulated Game results: the
        /// ROMs (or the folders holding them), relative to the scanned folder, go into the scanner's exclusions so later
        /// scans skip them. Returns the entries added (already-listed ones and paths outside the folder are skipped; a
        /// ROM directly in the scanned folder has no folder to exclude).
        /// </summary>
        public static List<string> AddExclusions(GameScannerConfig config, string scannedFolder, IEnumerable<string> romPaths, bool folders)
        {
            var added = new List<string>();
            var list = folders ? (config.ExcludedDirectories ??= new List<string>()) : (config.ExcludedFiles ??= new List<string>());
            var root = Path.GetFullPath(scannedFolder);
            foreach (var rom in romPaths.Where(a => !string.IsNullOrWhiteSpace(a)))
            {
                var target = folders ? Path.GetDirectoryName(Path.GetFullPath(rom)) : Path.GetFullPath(rom);
                if (target == null)
                {
                    continue;
                }

                var relative = Path.GetRelativePath(root, target);
                if (relative == "." || relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
                {
                    continue;
                }

                if (!list.Contains(relative, StringComparer.OrdinalIgnoreCase))
                {
                    list.Add(relative);
                    added.Add(relative);
                }
            }

            return added;
        }

        private static readonly ILogger logger = LogManager.GetLogger();

        /// <summary>Why a configuration can't be scanned, or null when it can.</summary>
        public static string Validate(GameScannerConfig config, GameDatabase database)
        {
            if (config.EmulatorId == Guid.Empty || config.EmulatorProfileId.IsNullOrEmpty())
            {
                return "Choose an emulator and a profile.";
            }

            var emulator = database.Emulators[config.EmulatorId];
            if (emulator?.GetProfile(config.EmulatorProfileId) == null)
            {
                return "The emulator or profile no longer exists.";
            }

            if (config.Directory.IsNullOrWhiteSpace())
            {
                return "Choose a folder to scan.";
            }

            if (!Directory.Exists(PlaynitePaths.ExpandVariables(config.Directory, emulator.InstallDir, true)))
            {
                return $"The folder {config.Directory} doesn't exist.";
            }

            return null;
        }

        /// <summary>Scans the configurations' folders; games already imported are left out (upstream's GameScanner does that).</summary>
        public static List<ScannedGame> Scan(IEnumerable<GameScannerConfig> configs, GameDatabase database, CancellationToken token,
            out List<Platform> newPlatforms, out List<Region> newRegions, Action<GameScannerConfig> onConfig = null)
        {
            var games = new List<ScannedGame>();
            var foundPlatforms = new List<Platform>();
            var foundRegions = new List<Region>();
            foreach (var config in configs)
            {
                token.ThrowIfCancellationRequested();
                onConfig?.Invoke(config);
                games.AddRange(new GameScanner(config, database).Scan(token, out var platforms, out var regions));
                foundPlatforms.AddRange(platforms.Where(p => !foundPlatforms.Any(a => a.Id == p.Id)));
                foundRegions.AddRange(regions.Where(r => !foundRegions.Any(a => a.Id == r.Id)));
            }

            newPlatforms = foundPlatforms;
            newRegions = foundRegions;
            return games;
        }

        /// <summary>Adds the checked games (upstream's Import button); returns the games added.</summary>
        public static List<Game> Import(IEnumerable<ScannedGame> scanned, List<Platform> newPlatforms, List<Region> newRegions,
            GameDatabase database, string esDeFolder = null, string esDeRomFolder = null)
        {
            var toImport = scanned.Where(a => a.Import && a.Roms?.Any(r => r.Import) == true).ToList();
            var added = new List<Game>();
            var statusSettings = database.GetCompletionStatusSettings();
            using (database.BufferedUpdate())
            {
                // Platforms and regions found only in ROM names are new: add those some game uses.
                foreach (var platform in newPlatforms ?? new List<Platform>())
                {
                    if (database.Platforms[platform.Id] == null && toImport.Any(g => g.Platforms?.Any(p => p.Id == platform.Id) == true))
                    {
                        database.Platforms.Add(platform);
                    }
                }

                foreach (var region in newRegions ?? new List<Region>())
                {
                    if (database.Regions[region.Id] == null && toImport.Any(g => g.Regions?.Any(p => p.Id == region.Id) == true))
                    {
                        database.Regions.Add(region);
                    }
                }

                foreach (var scannedGame in toImport)
                {
                    var game = scannedGame.ToGame();
                    game.Added = DateTime.Now;
                    if (statusSettings.DefaultStatus != Guid.Empty)
                    {
                        game.CompletionStatusId = statusSettings.DefaultStatus;
                    }

                    database.Games.Add(game);
                    AddEsDeMedia(game, scannedGame, database, esDeFolder, esDeRomFolder);
                    added.Add(game);
                }
            }

            // What ES-DE knows about them: play history, flags, scraped fields, per-game emulator, collections.
            if (esDeFolder != null && added.Count > 0 && EsDe.SyncEnabled())
            {
                EsDe.Sync(database, esDeFolder, esDeRomFolder, added, added.Select(a => a.Id).ToHashSet());
            }

            return added;
        }

        /// <summary>Upstream's emulated part of Update Game Library: scans and imports every configuration included in bulk updates.</summary>
        /// <param name="home">Home folder ES-DE's artwork is looked for in (tests use a temporary one).</param>
        public static List<Game> UpdateAll(GameDatabase database, CancellationToken token, List<string> errors = null, string home = null)
        {
            var added = new List<Game>();
            var esDe = EsDe.FindDataFolder(home);
            var esDeRoms = esDe == null ? null : EsDe.FindRomFolder(esDe, home);
            foreach (var config in database.GameScanners.Where(a => a.InGlobalUpdate).ToList())
            {
                token.ThrowIfCancellationRequested();
                var problem = Validate(config, database);
                if (problem != null)
                {
                    logger.Warn($"Skipping emulated folder {config.Name}: {problem}");
                    errors?.Add($"{config.Name}: {problem}");
                    continue;
                }

                try
                {
                    var games = Scan(new[] { config }, database, token, out var platforms, out var regions);
                    added.AddRange(Import(games, platforms, regions, database, esDe, esDeRoms));
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
                {
                    logger.Error(e, $"Failed to import emulated games from {config.Name} ({config.Directory}).");
                    errors?.Add($"{config.Name}: {e.Message}");
                }
            }

            // Games already here pick up what changed in ES-DE since (time played there, favorites, collections).
            if (esDe != null && EsDe.SyncEnabled())
            {
                try
                {
                    var synced = EsDe.Sync(database, esDe, esDeRoms, database.Games.ToList());
                    if (synced > 0)
                    {
                        logger.Info($"Updated {synced} games from ES-DE's gamelists and collections.");
                    }
                }
                catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
                {
                    logger.Error(e, "Failed to read ES-DE's gamelists.");
                    errors?.Add($"ES-DE: {e.Message}");
                }
            }

            return added;
        }

        /// <summary>Scan configurations for ES-DE's systems, one per system folder with games (those set up already are left out).</summary>
        public static List<GameScannerConfig> ConfigsFromEsDe(string esDeFolder, string romFolder, GameDatabase database, IEnumerable<GameScannerConfig> existing,
            List<string> skipped = null, IEnumerable<Emulator> emulators = null)
        {
            emulators ??= database.Emulators;
            var result = new List<GameScannerConfig>();
            foreach (var system in EsDe.ListSystems(esDeFolder, romFolder))
            {
                if (existing.Any(c => PathsEqual(c.Directory, system.Folder)))
                {
                    continue;
                }

                var (emulator, profile) = EsDe.ChooseProfile(system, emulators, database);
                if (emulator == null)
                {
                    skipped?.Add(system.Name);
                    continue;
                }

                // The folder says which system it is; profiles often run several (Gambatte: Game Boy and Game Boy Color).
                var platform = database.Platforms.FirstOrDefault(a => a.SpecificationId == system.PlatformId);
                result.Add(new GameScannerConfig
                {
                    Name = $"ES-DE: {system.Name}",
                    Directory = system.Folder,
                    EmulatorId = emulator.Id,
                    EmulatorProfileId = profile.Id,
                    OverridePlatformId = platform?.Id ?? Guid.Empty,
                    InGlobalUpdate = true,
                    ScanSubfolders = true,
                    MergeRelatedFiles = true,
                    ScanInsideArchives = false
                });
            }

            return result;
        }

        private static bool PathsEqual(string a, string b) =>
            !a.IsNullOrEmpty() && !b.IsNullOrEmpty()
            && string.Equals(a.TrimEnd('/'), b.TrimEnd('/'), StringComparison.Ordinal);

        /// <summary>Cover and background from ES-DE's downloaded_media, for ROMs in its ROM folder.</summary>
        private static void AddEsDeMedia(Game game, ScannedGame scanned, GameDatabase database, string esDeFolder, string romFolder)
        {
            var rom = scanned.Roms?.FirstOrDefault(a => a.Import)?.Path;
            if (esDeFolder == null || romFolder == null || rom == null)
            {
                return;
            }

            var relative = Path.GetRelativePath(romFolder, rom);
            if (relative.StartsWith("..") || Path.IsPathRooted(relative) || !relative.Contains(Path.DirectorySeparatorChar))
            {
                return;
            }

            var system = relative.Substring(0, relative.IndexOf(Path.DirectorySeparatorChar));
            var (cover, background) = EsDe.FindMedia(esDeFolder, system, rom);
            if (cover == null && background == null)
            {
                return;
            }

            try
            {
                if (cover != null)
                {
                    game.CoverImage = database.AddFile(cover, game.Id, true, CancellationToken.None);
                }

                if (background != null)
                {
                    game.BackgroundImage = database.AddFile(background, game.Id, true, CancellationToken.None);
                }

                database.Games.Update(game);
            }
            catch (Exception e)
            {
                logger.Warn($"Couldn't copy ES-DE artwork for {game.Name}: {e.Message}");
            }
        }
    }
}
