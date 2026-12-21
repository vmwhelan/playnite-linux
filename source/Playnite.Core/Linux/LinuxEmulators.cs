using Playnite.Common;
using Playnite.Database;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Playnite.Linux
{
    /// <summary>How an emulator is installed on Linux.</summary>
    public enum EmulatorSource
    {
        /// <summary>A program on PATH (distribution package, or a link to an AppImage).</summary>
        Path,
        Flatpak,
        /// <summary>A program or AppImage found in a folder.</summary>
        Folder
    }

    /// <summary>What Playnite knows about an upstream emulator definition on Linux.</summary>
    public class LinuxEmulatorInfo
    {
        /// <summary>Program names, as on PATH or as the start of an AppImage's file name.</summary>
        public string[] Executables { get; init; } = Array.Empty<string>();

        public string Flatpak { get; init; }

        /// <summary>Linux arguments for a profile, where upstream's don't fit (by profile name).</summary>
        public Dictionary<string, string> Arguments { get; init; } = new();

        /// <summary>File types for a profile, where upstream's don't fit (by profile name).</summary>
        public Dictionary<string, List<string>> Extensions { get; init; } = new();

        /// <summary>
        /// Put before every profile's arguments so the emulator starts fullscreen, where upstream leaves that to the
        /// emulator's own settings (RetroArch: Windows setups usually have fullscreen on, Linux ones start windowed).
        /// </summary>
        public string FullscreenArgument { get; init; }

        /// <summary>Upstream profiles that make no sense on Linux.</summary>
        public HashSet<string> SkipProfiles { get; init; } = new();
    }

    public class DetectedEmulatorProfile
    {
        public string Name { get; set; }
        public string Arguments { get; set; }
        /// <summary>Platform ids (Playnite's platform list).</summary>
        public List<string> Platforms { get; set; } = new();
        public List<string> ImageExtensions { get; set; } = new();
    }

    /// <summary>An installed emulator, ready to be added (upstream: Configure Emulators › Import).</summary>
    public class DetectedEmulator
    {
        public string DefinitionId { get; set; }
        public string Name { get; set; }
        public EmulatorSource Source { get; set; }

        /// <summary>The program started: the emulator itself, or flatpak.</summary>
        public string Executable { get; set; }

        /// <summary>Put before each profile's arguments ("run org.example.Emu" for Flatpak).</summary>
        public string ArgumentsPrefix { get; set; }

        public string FlatpakId { get; set; }
        public List<DetectedEmulatorProfile> Profiles { get; set; } = new();

        public string SourceText => Source switch
        {
            EmulatorSource.Flatpak => $"Flatpak: {FlatpakId}",
            _ => Executable
        };
    }

    /// <summary>Where emulators and RetroArch cores are looked for (tests replace it).</summary>
    public class EmulatorEnvironment
    {
        public string Home { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        public Func<string, string> FindInPath { get; set; } = WindowsCompat.FindInPath;

        public List<string> FlatpakRoots => new()
        {
            System.IO.Path.Combine(Home, ".local", "share", "flatpak"),
            "/var/lib/flatpak"
        };

        /// <summary>Folders where AppImages are usually kept.</summary>
        public List<string> AppImageFolders => new()
        {
            System.IO.Path.Combine(Home, "Applications"),
            System.IO.Path.Combine(Home, "AppImages"),
            System.IO.Path.Combine(Home, ".local", "bin")
        };

        /// <summary>RetroArch core folders: its configured one, the usual package folders, and the Flatpak's.</summary>
        public List<string> RetroArchCoreFolders(bool flatpak)
        {
            if (flatpak)
            {
                return new List<string> { System.IO.Path.Combine(Home, ".var", "app", "org.libretro.RetroArch", "config", "retroarch", "cores") };
            }

            var folders = new List<string>();
            var config = System.IO.Path.Combine(Home, ".config", "retroarch", "retroarch.cfg");
            try
            {
                if (File.Exists(config))
                {
                    var match = Regex.Match(File.ReadAllText(config), "^\\s*libretro_directory\\s*=\\s*\"([^\"]*)\"", RegexOptions.Multiline);
                    if (match.Success && !match.Groups[1].Value.IsNullOrWhiteSpace())
                    {
                        var dir = match.Groups[1].Value.Trim();
                        folders.Add(dir.StartsWith("~") ? Home + dir.Substring(1) : dir);
                    }
                }
            }
            catch (IOException)
            {
            }

            folders.Add(System.IO.Path.Combine(Home, ".config", "retroarch", "cores"));
            folders.AddRange(new[] { "/usr/lib/libretro", "/usr/lib64/libretro", "/usr/lib/x86_64-linux-gnu/libretro", "/usr/local/lib/libretro" });
            return folders.Distinct().ToList();
        }
    }

    /// <summary>
    /// Upstream's emulator definitions on Linux: which program each one is, how to find it installed,
    /// and its profiles as ready-to-run custom profiles (exact program and arguments), so upstream's own
    /// emulator start and ROM scanning code runs them unchanged.
    /// </summary>
    public static class LinuxEmulators
    {
        public const string RetroArchId = "retroarch";

        public static readonly IReadOnlyDictionary<string, LinuxEmulatorInfo> Known = new Dictionary<string, LinuxEmulatorInfo>
        {
            ["retroarch"] = new() { Executables = new[] { "retroarch" }, Flatpak = "org.libretro.RetroArch", FullscreenArgument = "-f" },
            ["rpcs3"] = new()
            {
                Executables = new[] { "rpcs3" },
                Flatpak = "net.rpcs3.RPCS3",
                // Upstream imports installed PS3 games with a PowerShell script; on Linux RPCS3 boots disc images directly.
                Arguments = { ["Default"] = "--no-gui \"{ImagePath}\"" },
                Extensions = { ["Default"] = new List<string> { "iso" } },
                SkipProfiles = { "Default QT6" }
            },
            ["ryujinx"] = new()
            {
                Executables = new[] { "Ryujinx", "ryujinx", "Ryujinx.sh" },
                Flatpak = "io.github.ryubing.Ryujinx",
                SkipProfiles = { "Avalonia" }
            },
            ["eden"] = new() { Executables = new[] { "eden" }, Flatpak = "dev.eden_emu.eden" },
            ["azahar"] = new() { Executables = new[] { "azahar", "azahar-qt" }, Flatpak = "org.azahar_emu.Azahar" },
            ["citra"] = new() { Executables = new[] { "citra-qt", "citra" } },
            ["lime3ds"] = new() { Executables = new[] { "lime3ds", "lime3ds-gui" } },
            ["xenia"] = new()
            {
                Executables = new[] { "xenia_canary", "xenia-canary", "xenia" },
                SkipProfiles = { "Default", "Canary Netplay" }
            },
            ["pcsx2"] = new() { Executables = new[] { "pcsx2-qt", "pcsx2" }, Flatpak = "net.pcsx2.PCSX2" },
            ["duckstation"] = new() { Executables = new[] { "duckstation-qt", "duckstation" }, Flatpak = "org.duckstation.DuckStation" },
            ["ppsspp"] = new() { Executables = new[] { "PPSSPPSDL", "ppsspp", "PPSSPPQt" }, Flatpak = "org.ppsspp.PPSSPP" },
            ["dolphin"] = new() { Executables = new[] { "dolphin-emu" }, Flatpak = "org.DolphinEmu.dolphin-emu" },
            ["cemu"] = new() { Executables = new[] { "cemu", "Cemu" }, Flatpak = "info.cemu.Cemu" },
            ["melonds"] = new() { Executables = new[] { "melonDS" }, Flatpak = "net.kuribo64.melonDS" },
            ["mgba"] = new() { Executables = new[] { "mgba-qt", "mgba" }, Flatpak = "io.mgba.mGBA" },
            ["desmume"] = new() { Executables = new[] { "desmume" }, Flatpak = "org.desmume.DeSmuME" },
            ["dosbox"] = new() { Executables = new[] { "dosbox" } },
            ["dosbox_staging"] = new() { Executables = new[] { "dosbox-staging", "dosbox" }, Flatpak = "io.github.dosbox-staging" },
            ["dosbox_x"] = new() { Executables = new[] { "dosbox-x" }, Flatpak = "com.dosbox_x.DOSBox-X" },
            ["scummvm"] = new() { Executables = new[] { "scummvm" }, Flatpak = "org.scummvm.ScummVM" },
            ["mame"] = new() { Executables = new[] { "mame" } },
            ["flycast"] = new() { Executables = new[] { "flycast" }, Flatpak = "org.flycast.Flycast" },
            ["xemu"] = new() { Executables = new[] { "xemu" }, Flatpak = "app.xemu.xemu" },
            ["vita3k"] = new() { Executables = new[] { "Vita3K", "vita3k" } },
            ["shadps4"] = new() { Executables = new[] { "shadps4", "shadPS4" }, Flatpak = "net.shadps4.shadPS4" },
            ["snes9x"] = new() { Executables = new[] { "snes9x-gtk", "snes9x" }, Flatpak = "com.snes9x.Snes9x" },
            ["stella"] = new() { Executables = new[] { "stella" } },
            ["ares"] = new() { Executables = new[] { "ares" }, Flatpak = "dev.ares.ares" },
            ["bsnes"] = new() { Executables = new[] { "bsnes" } },
            ["fceux"] = new() { Executables = new[] { "fceux" } },
            ["nestopia"] = new() { Executables = new[] { "nestopia" } },
            ["mesen"] = new() { Executables = new[] { "Mesen", "mesen" } },
            ["blastem"] = new() { Executables = new[] { "blastem" } },
            ["sameboy"] = new() { Executables = new[] { "sameboy" } },
            ["fs-uae"] = new() { Executables = new[] { "fs-uae" } },
            ["mednafen"] = new() { Executables = new[] { "mednafen" } },
            ["simple64"] = new() { Executables = new[] { "simple64-gui" } },
            ["gopher64"] = new() { Executables = new[] { "gopher64" }, Flatpak = "io.github.gopher64.gopher64" },
            ["rosaliesmupengui"] = new() { Executables = new[] { "RMG" }, Flatpak = "com.github.Rosalie241.RMG" },
            ["supermodel"] = new() { Executables = new[] { "supermodel" } },
            ["ruffle"] = new() { Executables = new[] { "ruffle" } },
            ["sudachi"] = new() { Executables = new[] { "sudachi" } },
            ["citron"] = new() { Executables = new[] { "citron" } },
        };

        /// <summary>Emulators installed on this computer: programs on PATH, Flatpaks, and AppImages in the usual folders.</summary>
        public static List<DetectedEmulator> Detect(IList<EmulatorDefinition> definitions, EmulatorEnvironment env = null)
        {
            env ??= new EmulatorEnvironment();
            var result = new List<DetectedEmulator>();
            foreach (var definition in definitions)
            {
                if (!Known.TryGetValue(definition.Id, out var info))
                {
                    continue;
                }

                var onPath = info.Executables.Select(a => env.FindInPath(a)).FirstOrDefault(a => a != null);
                if (onPath != null)
                {
                    AddDetected(result, definition, info, env, EmulatorSource.Path, onPath, null, null);
                }

                if (!info.Flatpak.IsNullOrEmpty() && env.FlatpakRoots.Any(root => Directory.Exists(System.IO.Path.Combine(root, "app", info.Flatpak))))
                {
                    AddDetected(result, definition, info, env, EmulatorSource.Flatpak, env.FindInPath("flatpak") ?? "/usr/bin/flatpak", $"run {info.Flatpak}", info.Flatpak);
                }
            }

            foreach (var folder in env.AppImageFolders.Where(Directory.Exists))
            {
                foreach (var found in ScanFolder(folder, definitions, env, recursive: false))
                {
                    if (!result.Any(a => a.Executable == found.Executable))
                    {
                        result.Add(found);
                    }
                }
            }

            return result;
        }

        /// <summary>Emulator programs and AppImages in a folder (upstream: Configure Emulators › Import › Scan folder).</summary>
        public static List<DetectedEmulator> ScanFolder(string folder, IList<EmulatorDefinition> definitions, EmulatorEnvironment env = null, bool recursive = true)
        {
            env ??= new EmulatorEnvironment();
            var result = new List<DetectedEmulator>();
            var options = new EnumerationOptions { RecurseSubdirectories = recursive, IgnoreInaccessible = true, MaxRecursionDepth = 3 };
            var files = Directory.EnumerateFiles(folder, "*", options).ToList();
            foreach (var definition in definitions)
            {
                if (!Known.TryGetValue(definition.Id, out var info))
                {
                    continue;
                }

                var match = files.FirstOrDefault(file => IsEmulatorFile(file, info));
                if (match != null && !result.Any(a => a.Executable == match))
                {
                    AddDetected(result, definition, info, env, EmulatorSource.Folder, match, null, null);
                }
            }

            return result;
        }

        private static bool IsEmulatorFile(string path, LinuxEmulatorInfo info)
        {
            var name = System.IO.Path.GetFileName(path);
            var isAppImage = name.EndsWith(".AppImage", StringComparison.OrdinalIgnoreCase);
            if (!isAppImage && !info.Executables.Contains(name, StringComparer.Ordinal))
            {
                return false;
            }

            if (isAppImage)
            {
                // "rpcs3-v0.0.36-1234-linux64.AppImage", "DuckStation-x64.AppImage": the program name, then a separator.
                var stem = name.Substring(0, name.Length - ".AppImage".Length);
                var known = info.Executables.Select(a => Regex.Replace(a, "-(qt|gtk|gui)$", string.Empty, RegexOptions.IgnoreCase));
                if (!known.Any(a => stem.Equals(a, StringComparison.OrdinalIgnoreCase)
                    || Regex.IsMatch(stem, "^" + Regex.Escape(a) + "[-_ .]", RegexOptions.IgnoreCase)))
                {
                    return false;
                }
            }

            try
            {
                return (File.GetUnixFileMode(path) & UnixFileMode.UserExecute) != 0;
            }
            catch
            {
                return false;
            }
        }

        private static void AddDetected(List<DetectedEmulator> result, EmulatorDefinition definition, LinuxEmulatorInfo info, EmulatorEnvironment env,
            EmulatorSource source, string executable, string prefix, string flatpakId)
        {
            var profiles = Profiles(definition, info, env, source == EmulatorSource.Flatpak);
            if (profiles.Count == 0)
            {
                return;
            }

            result.Add(new DetectedEmulator
            {
                DefinitionId = definition.Id,
                Name = definition.Name,
                Source = source,
                Executable = executable,
                ArgumentsPrefix = prefix,
                FlatpakId = flatpakId,
                Profiles = profiles
            });
        }

        private static readonly Regex dllCore = new Regex("\"?\\.?\\\\?cores\\\\([^\"\\\\]+?)\\.dll\"?", RegexOptions.IgnoreCase);

        /// <summary>
        /// A definition's profiles with Linux arguments. RetroArch gets one profile per core that's
        /// installed, with upstream's "cores\x_libretro.dll" pointing at the core's .so file.
        /// </summary>
        public static List<DetectedEmulatorProfile> Profiles(EmulatorDefinition definition, LinuxEmulatorInfo info, EmulatorEnvironment env, bool flatpak)
        {
            var result = new List<DetectedEmulatorProfile>();
            var coreFolders = definition.Id == RetroArchId ? env.RetroArchCoreFolders(flatpak) : null;
            foreach (var profile in definition.Profiles ?? new List<EmulatorDefinitionProfile>())
            {
                // Script profiles start or find games with PowerShell; only those given Linux file types here are kept.
                if (profile.ScriptStartup || info.SkipProfiles.Contains(profile.Name)
                    || (profile.ScriptGameImport && !info.Extensions.ContainsKey(profile.Name)))
                {
                    continue;
                }

                var arguments = info.Arguments.TryGetValue(profile.Name, out var linuxArgs) ? linuxArgs : profile.StartupArguments ?? "\"{ImagePath}\"";
                var extensions = info.Extensions.TryGetValue(profile.Name, out var linuxExt) ? linuxExt : profile.ImageExtensions;
                if (extensions == null || extensions.Count == 0)
                {
                    continue;
                }

                if (coreFolders != null)
                {
                    var match = dllCore.Match(arguments);
                    if (!match.Success)
                    {
                        continue;
                    }

                    var coreFile = match.Groups[1].Value + ".so";
                    var corePath = coreFolders.Select(a => System.IO.Path.Combine(a, coreFile)).FirstOrDefault(File.Exists);
                    if (corePath == null)
                    {
                        continue;
                    }

                    arguments = arguments.Substring(0, match.Index) + "\"" + corePath + "\"" + arguments.Substring(match.Index + match.Length);
                }
                else if (arguments.Contains(".dll", StringComparison.OrdinalIgnoreCase) || arguments.Contains(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    // Points at Windows files next to the emulator: no use on Linux.
                    continue;
                }

                if (!info.FullscreenArgument.IsNullOrEmpty())
                {
                    arguments = info.FullscreenArgument + " " + arguments;
                }

                result.Add(new DetectedEmulatorProfile
                {
                    Name = profile.Name,
                    Arguments = arguments,
                    Platforms = profile.Platforms?.ToList() ?? new List<string>(),
                    ImageExtensions = extensions.ToList()
                });
            }

            return result;
        }

        /// <summary>The emulator as Playnite stores it: one custom profile per detected profile, platforms created as needed.</summary>
        public static Emulator CreateEmulator(DetectedEmulator detected, GameDatabase database)
        {
            var emulator = new Emulator(detected.Name)
            {
                BuiltInConfigId = detected.DefinitionId,
                InstallDir = detected.Source == EmulatorSource.Folder ? System.IO.Path.GetDirectoryName(detected.Executable) : null,
                CustomProfiles = new ObservableCollection<CustomEmulatorProfile>()
            };

            foreach (var profile in detected.Profiles)
            {
                var platforms = profile.Platforms.Count == 0 ? new List<Guid>()
                    : database.Platforms.Add(profile.Platforms.Select(a => (MetadataProperty)new MetadataSpecProperty(a)).ToList()).Select(a => a.Id).ToList();
                emulator.CustomProfiles.Add(new CustomEmulatorProfile
                {
                    Name = profile.Name,
                    Executable = detected.Executable,
                    Arguments = detected.ArgumentsPrefix.IsNullOrEmpty() ? profile.Arguments : detected.ArgumentsPrefix + " " + profile.Arguments,
                    Platforms = platforms,
                    ImageExtensions = profile.ImageExtensions.ToList()
                });
            }

            return emulator;
        }

        /// <summary>Whether an emulator like this one is in the database already (same definition, same program).</summary>
        public static bool IsAdded(DetectedEmulator detected, GameDatabase database) =>
            database.Emulators.Any(e => e.BuiltInConfigId == detected.DefinitionId
                && e.CustomProfiles?.Any(p => p.Executable == detected.Executable
                    && (detected.ArgumentsPrefix.IsNullOrEmpty() || p.Arguments?.StartsWith(detected.ArgumentsPrefix, StringComparison.Ordinal) == true)) == true);
    }
}
