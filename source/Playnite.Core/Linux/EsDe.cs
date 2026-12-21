using Playnite.Common;
using Playnite.Database;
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

    /// <summary>
    /// ES-DE (EmulationStation Desktop Edition): its ROM folders, one per system, and the emulator chosen
    /// for each. Playnite reads them to set up emulated game scans; it never writes to ES-DE's files.
    /// </summary>
    public static class EsDe
    {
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

            foreach (var folder in Directory.EnumerateDirectories(romFolder).OrderBy(a => a, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(folder);
                if (!SystemPlatforms.TryGetValue(name, out var platform) || !HasGames(folder))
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
                // ES-DE writes two root elements (alternativeEmulator, gameList), so wrap before parsing.
                var text = Regex.Replace(File.ReadAllText(gamelistPath), "<\\?xml[^>]*\\?>", string.Empty);
                var root = XElement.Parse("<root>" + text + "</root>");
                return root.Element("alternativeEmulator")?.Element("label")?.Value?.Trim();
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

            if (!system.AlternativeEmulator.IsNullOrEmpty())
            {
                // "Azahar (Standalone)", "RPCS3 ISO (Standalone)", "Mupen64Plus-Next": match by emulator or core name.
                var label = system.AlternativeEmulator;
                var picked = candidates.FirstOrDefault(c => c.Emulator.BuiltInConfigId != LinuxEmulators.RetroArchId
                    && label.StartsWith(c.Emulator.Name, StringComparison.OrdinalIgnoreCase));
                if (picked.Emulator == null)
                {
                    picked = candidates.FirstOrDefault(c => c.Emulator.BuiltInConfigId == LinuxEmulators.RetroArchId
                        && label.StartsWith(c.Profile.Name, StringComparison.OrdinalIgnoreCase));
                }

                if (picked.Emulator != null)
                {
                    return picked;
                }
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
