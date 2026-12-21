using Playnite.Common;
using Playnite.Database;
using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Playnite.Linux
{
    /// <summary>One ES-DE system folder with games in it.</summary>
    public class EsDeSystem
    {
        /// <summary>ES-DE's folder name ("snes", "psx").</summary>
        public string Name { get; set; }
        public string Folder { get; set; }
        /// <summary>Playnite's platform id.</summary>
        public string PlatformId { get; set; }
        /// <summary>The emulator chosen for this system in ES-DE ("Azahar (Standalone)"), if any.</summary>
        public string AlternativeEmulator { get; set; }
    }

    /// <summary>A game's entry in an ES-DE gamelist.xml: scraped fields, flags and play statistics.</summary>
    public class EsDeGameEntry
    {
        /// <summary>Full path of the ROM (or .m3u, or game folder).</summary>
        public string Path { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        /// <summary>0 to 1, as ES-DE stores it.</summary>
        public double? Rating { get; set; }
        public DateTime? ReleaseDate { get; set; }
        public string Developer { get; set; }
        public string Publisher { get; set; }
        public string Genre { get; set; }
        public bool Favorite { get; set; }
        public bool Hidden { get; set; }
        public bool Completed { get; set; }
        public ulong PlayCount { get; set; }
        /// <summary>Seconds.</summary>
        public ulong PlayTime { get; set; }
        public DateTime? LastPlayed { get; set; }
        /// <summary>The emulator picked for just this game ("Mesen", "Snes9x - Current").</summary>
        public string AlternativeEmulator { get; set; }
    }

    /// <summary>
    /// ES-DE (EmulationStation Desktop Edition): its ROM folders, one per system, and the emulator chosen
    /// for each. Playnite reads them to set up emulated game scans; it never writes to ES-DE's files.
    /// </summary>
    public static class EsDe
    {
        /// <summary>Whether library updates bring in ES-DE's gamelists and collections (Settings › Library).</summary>
        public static Func<bool> SyncEnabled { get; set; } = () => true;

        /// <summary>ES-DE system folder names and the platforms they hold.</summary>
        public static readonly IReadOnlyDictionary<string, string> SystemPlatforms = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["3do"] = "3do",
            ["amiga"] = "commodore_amiga",
            ["amigacd32"] = "commodore_amiga_cd32",
            ["amstradcpc"] = "amstrad_cpc",
            ["apple2"] = "apple_2",
            ["arcade"] = "arcade",
            ["atari2600"] = "atari_2600",
            ["atari5200"] = "atari_5200",
            ["atari7800"] = "atari_7800",
            ["atari800"] = "atari_8bit",
            ["atarijaguar"] = "atari_jaguar",
            ["atarilynx"] = "atari_lynx",
            ["atarist"] = "atari_st",
            ["c64"] = "commodore_64",
            ["colecovision"] = "coleco_vision",
            ["dos"] = "pc_dos",
            ["dreamcast"] = "sega_dreamcast",
            ["famicom"] = "nintendo_nes",
            ["fds"] = "nintendo_famicom_disk",
            ["gamegear"] = "sega_gamegear",
            ["gb"] = "nintendo_gameboy",
            ["gba"] = "nintendo_gameboyadvance",
            ["gbc"] = "nintendo_gameboycolor",
            ["gc"] = "nintendo_gamecube",
            ["genesis"] = "sega_genesis",
            ["intellivision"] = "mattel_intellivision",
            ["mame"] = "arcade",
            ["mastersystem"] = "sega_mastersystem",
            ["megacd"] = "sega_cd",
            ["megadrive"] = "sega_genesis",
            ["msx"] = "microsoft_msx",
            ["msx2"] = "microsoft_msx2",
            ["n3ds"] = "nintendo_3ds",
            ["n64"] = "nintendo_64",
            ["nds"] = "nintendo_ds",
            ["neogeo"] = "snk_neogeo_aes",
            ["neogeocd"] = "snk_neogeo_cd",
            ["nes"] = "nintendo_nes",
            ["ngp"] = "snk_neogeopocket",
            ["ngpc"] = "snk_neogeopocket_color",
            ["pcengine"] = "nec_turbografx_16",
            ["pcenginecd"] = "nec_turbografx_cd",
            ["pcfx"] = "nec_pcfx",
            ["ps2"] = "sony_playstation2",
            ["ps3"] = "sony_playstation3",
            ["ps4"] = "sony_playstation4",
            ["psp"] = "sony_psp",
            ["psvita"] = "sony_vita",
            ["psx"] = "sony_playstation",
            ["saturn"] = "sega_saturn",
            ["sega32x"] = "sega_32x",
            ["segacd"] = "sega_cd",
            ["sfc"] = "nintendo_super_nes",
            ["sg-1000"] = "sega_sg1000",
            ["snes"] = "nintendo_super_nes",
            ["snesna"] = "nintendo_super_nes",
            ["switch"] = "nintendo_switch",
            ["tg16"] = "nec_turbografx_16",
            ["tg-cd"] = "nec_turbografx_cd",
            ["vectrex"] = "vectrex",
            ["virtualboy"] = "nintendo_virtualboy",
            ["wii"] = "nintendo_wii",
            ["wiiu"] = "nintendo_wiiu",
            ["wonderswan"] = "bandai_wonderswan",
            ["wonderswancolor"] = "bandai_wonderswan_color",
            ["x68000"] = "sharp_x68000",
            ["xbox"] = "xbox",
            ["xbox360"] = "xbox360",
            ["zxspectrum"] = "sinclair_zxspectrum",
        };

        /// <summary>RetroArch cores ES-DE uses by default, for platforms with several (best first).</summary>
        public static readonly IReadOnlyDictionary<string, string[]> PreferredCores = new Dictionary<string, string[]>
        {
            ["sony_playstation"] = new[] { "Beetle PSX HW", "Beetle PSX", "SwanStation", "PCSX-ReARMed" },
            ["nintendo_super_nes"] = new[] { "Snes9x", "bsnes", "Snes9x 2010", "Snes9x 2005" },
            ["nintendo_gameboy"] = new[] { "Gambatte", "SameBoy", "mGBA", "TGB Dual" },
            ["nintendo_gameboycolor"] = new[] { "Gambatte", "SameBoy", "mGBA", "TGB Dual" },
            ["nintendo_gameboyadvance"] = new[] { "mGBA", "VBA-M", "gpSP" },
            ["nintendo_ds"] = new[] { "melonDS DS", "melonDS", "DeSmuME" },
            ["nintendo_64"] = new[] { "Mupen64Plus-Next", "ParaLLEl N64" },
            ["nintendo_nes"] = new[] { "Mesen", "Nestopia", "FCEUmm" },
            ["sega_genesis"] = new[] { "Genesis Plus GX", "PicoDrive", "BlastEm" },
            ["sega_mastersystem"] = new[] { "Genesis Plus GX", "PicoDrive" },
            ["sega_gamegear"] = new[] { "Genesis Plus GX", "PicoDrive" },
            ["sega_cd"] = new[] { "Genesis Plus GX", "PicoDrive" },
            ["pc_dos"] = new[] { "DOSBox-Pure", "DOSBox-core" },
            ["sony_psp"] = new[] { "PPSSPP" },
            ["sony_playstation2"] = new[] { "PCSX2", "LRPS2" },
            ["nec_turbografx_16"] = new[] { "Beetle PCE", "Beetle PCE Fast" },
            ["nec_turbografx_cd"] = new[] { "Beetle PCE", "Beetle PCE Fast" },
        };

        /// <summary>ES-DE's data folder (~/ES-DE, or the older ~/.emulationstation); null when ES-DE isn't set up.</summary>
        public static string FindDataFolder(string home = null)
        {
            home ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (var dir in new[] { Path.Combine(home, "ES-DE"), Path.Combine(home, ".emulationstation") })
            {
                if (File.Exists(Path.Combine(dir, "settings", "es_settings.xml")) || File.Exists(Path.Combine(dir, "es_settings.xml")))
                {
                    return dir;
                }
            }

            return null;
        }

        /// <summary>The ROM folder set in ES-DE (default ~/ROMs).</summary>
        public static string FindRomFolder(string dataFolder, string home = null)
        {
            home ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var settings = new[] { Path.Combine(dataFolder, "settings", "es_settings.xml"), Path.Combine(dataFolder, "es_settings.xml") }.FirstOrDefault(File.Exists);
            string configured = null;
            if (settings != null)
            {
                var match = Regex.Match(File.ReadAllText(settings), "<string\\s+name=\"ROMDirectory\"\\s+value=\"([^\"]*)\"");
                configured = match.Success ? System.Net.WebUtility.HtmlDecode(match.Groups[1].Value).Trim() : null;
            }

            if (configured.IsNullOrEmpty())
            {
                return Path.Combine(home, "ROMs");
            }

            return configured.StartsWith("~") ? home + configured.Substring(1) : configured;
        }

        /// <summary>The system folders that have something in them and a known platform.</summary>
        public static List<EsDeSystem> ListSystems(string dataFolder, string romFolder)
        {
            var result = new List<EsDeSystem>();
            if (!Directory.Exists(romFolder))
            {
                return result;
            }

            var custom = ReadCustomSystems(dataFolder);
            foreach (var folder in Directory.EnumerateDirectories(romFolder).OrderBy(a => a, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(folder);
                var platform = PlatformOf(name, custom);
                if (platform == null || !HasGames(folder))
                {
                    continue;
                }

                result.Add(new EsDeSystem
                {
                    Name = name,
                    Folder = folder,
                    PlatformId = platform,
                    AlternativeEmulator = ReadAlternativeEmulator(Path.Combine(dataFolder, "gamelists", name, "gamelist.xml"))
                });
            }

            return result;
        }

        private static bool HasGames(string folder)
        {
            try
            {
                // ES-DE puts systeminfo.txt and systems.txt in every folder it creates.
                return Directory.EnumerateFileSystemEntries(folder)
                    .Any(a => !Path.GetFileName(a).Equals("systeminfo.txt", StringComparison.OrdinalIgnoreCase)
                        && !Path.GetFileName(a).Equals("systems.txt", StringComparison.OrdinalIgnoreCase)
                        && !Path.GetFileName(a).StartsWith("."));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>The emulator chosen for a system in ES-DE, from its gamelist's &lt;alternativeEmulator&gt;.</summary>
        public static string ReadAlternativeEmulator(string gamelistPath)
        {
            if (!File.Exists(gamelistPath))
            {
                return null;
            }

            try
            {
                return ParseGamelist(gamelistPath).Element("alternativeEmulator")?.Element("label")?.Value?.Trim();
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// The profile to scan a system with: the emulator picked in ES-DE if it's set up here, else a
        /// standalone emulator for the platform, else RetroArch with ES-DE's default core.
        /// </summary>
        public static (Emulator Emulator, CustomEmulatorProfile Profile) ChooseProfile(EsDeSystem system, IEnumerable<Emulator> emulators, GameDatabase database)
        {
            var platform = database.Platforms.FirstOrDefault(a => a.SpecificationId == system.PlatformId);
            if (platform == null)
            {
                return (null, null);
            }

            var candidates = emulators
                .SelectMany(e => (e.CustomProfiles ?? new System.Collections.ObjectModel.ObservableCollection<CustomEmulatorProfile>())
                    .Where(p => p.Platforms?.Contains(platform.Id) == true)
                    .Select(p => (Emulator: e, Profile: p)))
                .ToList();
            if (candidates.Count == 0)
            {
                return (null, null);
            }

            // "Azahar (Standalone)", "RPCS3 ISO (Standalone)", "Mupen64Plus-Next": match by emulator or core name.
            var picked = MatchLabel(system.AlternativeEmulator, candidates);
            if (picked.Emulator != null)
            {
                return picked;
            }

            var standalone = candidates.FirstOrDefault(c => c.Emulator.BuiltInConfigId != LinuxEmulators.RetroArchId);
            if (standalone.Emulator != null)
            {
                return standalone;
            }

            if (PreferredCores.TryGetValue(system.PlatformId, out var cores))
            {
                foreach (var core in cores)
                {
                    var match = candidates.FirstOrDefault(c => c.Profile.Name.Equals(core, StringComparison.OrdinalIgnoreCase));
                    if (match.Emulator != null)
                    {
                        return match;
                    }
                }
            }

            return candidates[0];
        }

        private static XElement ParseGamelist(string path)
        {
            // ES-DE writes two root elements (alternativeEmulator, gameList), so wrap before parsing.
            var text = Regex.Replace(File.ReadAllText(path), "<\\?xml[^>]*\\?>", string.Empty);
            return XElement.Parse("<root>" + text + "</root>");
        }

        /// <summary>ES-DE's dates: 19980923T000000.</summary>
        public static DateTime? ParseDate(string value)
        {
            return !value.IsNullOrWhiteSpace() && DateTime.TryParseExact(value.Trim(), "yyyyMMdd'T'HHmmss",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeLocal, out var date) && date.Year > 1900
                ? date
                : null;
        }

        /// <summary>The games in a system's gamelist.xml, by the full path of their ROM. Empty if there's none.</summary>
        public static Dictionary<string, EsDeGameEntry> ReadGamelist(string gamelistPath, string systemFolder)
        {
            var result = new Dictionary<string, EsDeGameEntry>(StringComparer.Ordinal);
            if (!File.Exists(gamelistPath))
            {
                return result;
            }

            XElement root;
            try
            {
                root = ParseGamelist(gamelistPath);
            }
            catch (Exception e)
            {
                LogManager.GetLogger().Warn($"Couldn't read ES-DE gamelist {gamelistPath}: {e.Message}");
                return result;
            }

            var list = root.Element("gameList");
            foreach (var item in (list?.Elements("game") ?? Enumerable.Empty<XElement>()).Concat(list?.Elements("folder") ?? Enumerable.Empty<XElement>()))
            {
                var relative = item.Element("path")?.Value?.Trim();
                if (relative.IsNullOrEmpty())
                {
                    continue;
                }

                string Text(string name) => item.Element(name)?.Value?.Trim() is string v && v.Length > 0 ? v : null;
                bool Flag(string name) => string.Equals(Text(name), "true", StringComparison.OrdinalIgnoreCase);
                ulong Number(string name) => ulong.TryParse(Text(name), out var n) ? n : 0;
                var path = System.IO.Path.GetFullPath(System.IO.Path.Combine(systemFolder, relative.StartsWith("./") ? relative.Substring(2) : relative));
                result[path] = new EsDeGameEntry
                {
                    Path = path,
                    Name = Text("name"),
                    Description = Text("desc"),
                    Rating = double.TryParse(Text("rating"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var r) && r > 0 ? r : null,
                    ReleaseDate = ParseDate(Text("releasedate")),
                    Developer = Text("developer"),
                    Publisher = Text("publisher"),
                    Genre = Text("genre"),
                    Favorite = Flag("favorite"),
                    Hidden = Flag("hidden"),
                    Completed = Flag("completed"),
                    PlayCount = Number("playcount"),
                    PlayTime = Number("playtime"),
                    LastPlayed = ParseDate(Text("lastplayed")),
                    AlternativeEmulator = Text("altemulator")
                };
            }

            return result;
        }

        /// <summary>ES-DE's custom collections (collections/custom-NAME.cfg): collection name and the full paths of its games.</summary>
        public static Dictionary<string, HashSet<string>> ReadCollections(string dataFolder, string romFolder)
        {
            var result = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            var dir = System.IO.Path.Combine(dataFolder ?? string.Empty, "collections");
            if (dataFolder == null || !Directory.Exists(dir))
            {
                return result;
            }

            foreach (var file in Directory.EnumerateFiles(dir, "custom-*.cfg"))
            {
                var name = System.IO.Path.GetFileNameWithoutExtension(file).Substring("custom-".Length);
                var paths = new HashSet<string>(StringComparer.Ordinal);
                foreach (var line in File.ReadAllLines(file).Select(a => a.Trim()).Where(a => a.Length > 0))
                {
                    var path = line.Replace("%ROMPATH%", romFolder ?? string.Empty);
                    if (System.IO.Path.IsPathRooted(path))
                    {
                        paths.Add(System.IO.Path.GetFullPath(path));
                    }
                }

                if (name.Length > 0 && paths.Count > 0)
                {
                    result[name] = paths;
                }
            }

            return result;
        }

        /// <summary>
        /// Systems added in ES-DE's custom_systems/es_systems.xml: folder name and the platform of the ES-DE
        /// system it says it is (&lt;platform&gt;), for folders this list doesn't know.
        /// </summary>
        public static Dictionary<string, string> ReadCustomSystems(string dataFolder)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var file = System.IO.Path.Combine(dataFolder ?? string.Empty, "custom_systems", "es_systems.xml");
            if (dataFolder == null || !File.Exists(file))
            {
                return result;
            }

            try
            {
                foreach (var system in XElement.Parse(Regex.Replace(File.ReadAllText(file), "<\\?xml[^>]*\\?>", string.Empty)).DescendantsAndSelf("system"))
                {
                    var path = system.Element("path")?.Value?.Trim();
                    var folder = path.IsNullOrEmpty() ? system.Element("name")?.Value?.Trim() : System.IO.Path.GetFileName(path.TrimEnd('/', '\\'));
                    // <platform> may list several ("snes, sfc"); the first known one counts.
                    var platform = (system.Element("platform")?.Value ?? system.Element("name")?.Value ?? string.Empty)
                        .Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(a => SystemPlatforms.TryGetValue(a, out var id) ? id : null)
                        .FirstOrDefault(a => a != null);
                    if (!folder.IsNullOrEmpty() && platform != null)
                    {
                        result[folder] = platform;
                    }
                }
            }
            catch (Exception e)
            {
                LogManager.GetLogger().Warn($"Couldn't read ES-DE custom systems {file}: {e.Message}");
            }

            return result;
        }

        /// <summary>The platform of an ES-DE system folder: ES-DE's own systems, then custom ones.</summary>
        public static string PlatformOf(string folderName, IReadOnlyDictionary<string, string> customSystems) =>
            customSystems != null && customSystems.TryGetValue(folderName, out var custom) ? custom
            : SystemPlatforms.TryGetValue(folderName, out var known) ? known
            : null;

        /// <summary>ES-DE's names for RetroArch cores that upstream's profiles call something else.</summary>
        public static readonly IReadOnlyDictionary<string, string> LabelAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["LRPS2"] = "PCSX2",
            ["Mednafen PSX"] = "Beetle PSX",
            ["Mednafen PSX HW"] = "Beetle PSX HW",
        };

        /// <summary>
        /// The emulator profile an ES-DE label names: a standalone emulator ("Azahar (Standalone)") by name, else a
        /// RetroArch profile by core name ("Mupen64Plus-Next", "Snes9x - Current").
        /// </summary>
        public static (Emulator Emulator, CustomEmulatorProfile Profile) MatchLabel(string label, IReadOnlyList<(Emulator Emulator, CustomEmulatorProfile Profile)> candidates)
        {
            if (label.IsNullOrEmpty())
            {
                return (null, null);
            }

            var picked = candidates.FirstOrDefault(c => c.Emulator.BuiltInConfigId != LinuxEmulators.RetroArchId
                && label.StartsWith(c.Emulator.Name, StringComparison.OrdinalIgnoreCase));
            if (picked.Emulator == null)
            {
                var core = LabelAliases.TryGetValue(label, out var alias) ? alias : label;
                // Longest name first: "Snes9x 2010" isn't "Snes9x".
                picked = candidates.Where(c => c.Emulator.BuiltInConfigId == LinuxEmulators.RetroArchId)
                    .OrderByDescending(c => c.Profile.Name?.Length ?? 0)
                    .FirstOrDefault(c => !c.Profile.Name.IsNullOrEmpty() && core.StartsWith(c.Profile.Name, StringComparison.OrdinalIgnoreCase));
            }

            return picked;
        }

        /// <summary>Every emulator profile for a platform (by Playnite's platform id).</summary>
        public static List<(Emulator Emulator, CustomEmulatorProfile Profile)> ProfilesFor(IEnumerable<Guid> platformIds, IEnumerable<Emulator> emulators)
        {
            var ids = platformIds?.ToHashSet() ?? new HashSet<Guid>();
            return emulators
                .SelectMany(e => (e.CustomProfiles ?? new System.Collections.ObjectModel.ObservableCollection<CustomEmulatorProfile>())
                    .Where(p => p.Platforms?.Any(ids.Contains) == true)
                    .Select(p => (Emulator: e, Profile: p)))
                .ToList();
        }

        /// <summary>The full ROM paths of an emulated game.</summary>
        public static IEnumerable<string> RomPaths(Game game) =>
            (game.Roms ?? new System.Collections.ObjectModel.ObservableCollection<GameRom>())
                .Select(r => r.Path?.Replace("{InstallDir}", game.InstallDirectory?.TrimEnd('/') ?? string.Empty))
                .Where(a => !a.IsNullOrEmpty() && System.IO.Path.IsPathRooted(a))
                .Select(a => System.IO.Path.GetFullPath(a));

        /// <summary>
        /// Brings ES-DE's data for a game into Playnite. Scraped fields only fill what's empty; favorite, hidden
        /// and completed are added (never cleared); play count, time and last played take the larger value, so
        /// time played in either program counts. A new game also gets the emulator picked for it in ES-DE and
        /// its collections as categories. True if the game changed.
        /// </summary>
        public static bool ApplyEntry(Game game, EsDeGameEntry entry, GameDatabase database, bool isNew, IEnumerable<string> collections = null)
        {
            var changed = false;
            if (entry != null)
            {
                var stem = System.IO.Path.GetFileNameWithoutExtension(entry.Path);
                if (isNew && !entry.Name.IsNullOrEmpty() && entry.Name != stem && entry.Name != game.Name)
                {
                    // Scraped or edited in ES-DE (an unscraped entry is just the file name).
                    game.Name = entry.Name;
                    changed = true;
                }

                if (game.Description.IsNullOrWhiteSpace() && !entry.Description.IsNullOrEmpty())
                {
                    game.Description = entry.Description;
                    changed = true;
                }

                if (game.ReleaseDate == null && entry.ReleaseDate is DateTime date)
                {
                    game.ReleaseDate = new ReleaseDate(date);
                    changed = true;
                }

                if (game.CommunityScore == null && entry.Rating is double rating)
                {
                    game.CommunityScore = (int)Math.Round(Math.Clamp(rating, 0, 1) * 100);
                    changed = true;
                }

                List<Guid> Names(string value, Func<string, Guid> add) =>
                    value.Split(new[] { " / ", ",", ";" }, StringSplitOptions.RemoveEmptyEntries).Select(a => a.Trim()).Where(a => a.Length > 0).Select(add).Distinct().ToList();

                if (!game.DeveloperIds.HasItems() && !entry.Developer.IsNullOrEmpty())
                {
                    game.DeveloperIds = Names(entry.Developer, n => database.Companies.Add(n).Id);
                    changed = true;
                }

                if (!game.PublisherIds.HasItems() && !entry.Publisher.IsNullOrEmpty())
                {
                    game.PublisherIds = Names(entry.Publisher, n => database.Companies.Add(n).Id);
                    changed = true;
                }

                if (!game.GenreIds.HasItems() && !entry.Genre.IsNullOrEmpty())
                {
                    game.GenreIds = Names(entry.Genre, n => database.Genres.Add(n).Id);
                    changed = true;
                }

                if (entry.Favorite && !game.Favorite)
                {
                    game.Favorite = changed = true;
                }

                if (entry.Hidden && !game.Hidden)
                {
                    game.Hidden = changed = true;
                }

                if (entry.Completed)
                {
                    var completed = database.CompletionStatuses.FirstOrDefault(a => string.Equals(a.Name, "Completed", StringComparison.OrdinalIgnoreCase));
                    var settings = database.GetCompletionStatusSettings();
                    if (completed != null && game.CompletionStatusId != completed.Id
                        && (game.CompletionStatusId == Guid.Empty || game.CompletionStatusId == settings.DefaultStatus || game.CompletionStatusId == settings.PlayedStatus))
                    {
                        game.CompletionStatusId = completed.Id;
                        changed = true;
                    }
                }

                if (entry.PlayTime > game.Playtime)
                {
                    game.Playtime = entry.PlayTime;
                    changed = true;
                }

                if (entry.PlayCount > game.PlayCount)
                {
                    game.PlayCount = entry.PlayCount;
                    changed = true;
                }

                if (entry.LastPlayed is DateTime played && (game.LastActivity == null || played > game.LastActivity))
                {
                    game.LastActivity = played;
                    changed = true;
                }

                if (isNew && !entry.AlternativeEmulator.IsNullOrEmpty())
                {
                    var action = game.GameActions?.FirstOrDefault(a => a.Type == GameActionType.Emulator);
                    var (emulator, profile) = MatchLabel(entry.AlternativeEmulator, ProfilesFor(game.PlatformIds, database.Emulators));
                    if (action != null && profile != null && action.EmulatorProfileId != profile.Id)
                    {
                        action.EmulatorId = emulator.Id;
                        action.EmulatorProfileId = profile.Id;
                        changed = true;
                    }
                }
            }

            foreach (var collection in collections ?? Enumerable.Empty<string>())
            {
                var id = database.Categories.Add(collection).Id;
                if (game.CategoryIds?.Contains(id) != true)
                {
                    game.CategoryIds = (game.CategoryIds ?? new List<Guid>()).Append(id).ToList();
                    changed = true;
                }
            }

            return changed;
        }

        /// <summary>
        /// ES-DE's gamelists and collections for every game whose ROM is in ES-DE's ROM folder
        /// (<paramref name="newGames"/> also get the per-game emulator). Returns the number of games changed.
        /// </summary>
        public static int Sync(GameDatabase database, string dataFolder, string romFolder, IEnumerable<Game> games, ICollection<Guid> newGames = null)
        {
            if (dataFolder == null || romFolder == null || !Directory.Exists(romFolder))
            {
                return 0;
            }

            var root = System.IO.Path.GetFullPath(romFolder).TrimEnd('/') + "/";
            var gamelists = new Dictionary<string, Dictionary<string, EsDeGameEntry>>(StringComparer.Ordinal);
            var collections = ReadCollections(dataFolder, romFolder);
            var changedCount = 0;
            using (database.BufferedUpdate())
            {
                foreach (var game in games.ToList())
                {
                    var roms = RomPaths(game).Where(a => a.StartsWith(root, StringComparison.Ordinal)).ToList();
                    if (roms.Count == 0)
                    {
                        continue;
                    }

                    EsDeGameEntry entry = null;
                    foreach (var rom in roms)
                    {
                        var system = rom.Substring(root.Length).Split('/')[0];
                        if (!gamelists.TryGetValue(system, out var list))
                        {
                            list = gamelists[system] = ReadGamelist(System.IO.Path.Combine(dataFolder, "gamelists", system, "gamelist.xml"), System.IO.Path.Combine(root, system));
                        }

                        // Multi-disc games: ES-DE may list the .m3u, a disc, or the game's folder.
                        entry = list.TryGetValue(rom, out var found) ? found
                            : list.TryGetValue(System.IO.Path.GetDirectoryName(rom) ?? string.Empty, out var folder) ? folder
                            : null;
                        if (entry != null)
                        {
                            break;
                        }
                    }

                    var inCollections = collections.Where(c => roms.Any(c.Value.Contains)).Select(c => c.Key).ToList();
                    if (ApplyEntry(game, entry, database, newGames?.Contains(game.Id) == true, inCollections))
                    {
                        database.Games.Update(game);
                        changedCount++;
                    }
                }
            }

            return changedCount;
        }

        /// <summary>Artwork ES-DE downloaded for a ROM: cover, and a background (fan art, else a screenshot).</summary>
        public static (string Cover, string Background) FindMedia(string dataFolder, string system, string romPath)
        {
            if (dataFolder == null || romPath.IsNullOrEmpty())
            {
                return (null, null);
            }

            var stem = Path.GetFileNameWithoutExtension(romPath);
            string Find(string kind)
            {
                var dir = Path.Combine(dataFolder, "downloaded_media", system, kind);
                return new[] { ".png", ".jpg", ".jpeg", ".webp" }.Select(ext => Path.Combine(dir, stem + ext)).FirstOrDefault(File.Exists);
            }

            return (Find("covers"), Find("fanart") ?? Find("screenshots"));
        }
    }
}
