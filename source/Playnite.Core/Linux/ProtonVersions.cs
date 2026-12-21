using Playnite.Libraries;
using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Playnite.Linux
{
    public record ProtonVersion(string Name, string Path);

    /// <summary>
    /// Finds Proton builds umu-run can use as PROTONPATH: Valve's Proton installed through
    /// Steam, and custom builds (Proton GE and others) in compatibilitytools.d.
    /// </summary>
    public static class ProtonVersions
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        public static List<ProtonVersion> Find(string steamRoot = null)
        {
            var steam = new SteamLibrary(steamRoot);
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var toolDirs = new List<string>
            {
                Path.Combine(home, ".local/share/Steam/compatibilitytools.d"),
                Path.Combine(home, ".steam/root/compatibilitytools.d"),
                Path.Combine(home, ".var/app/com.valvesoftware.Steam/.local/share/Steam/compatibilitytools.d")
            };

            var candidates = new List<string>();
            try
            {
                if (steam.IsAvailable)
                {
                    toolDirs.Insert(0, Path.Combine(steam.Root, "compatibilitytools.d"));
                    foreach (var library in steam.GetLibraryFolders())
                    {
                        var common = Path.Combine(library, "common");
                        if (Directory.Exists(common))
                        {
                            candidates.AddRange(Directory.EnumerateDirectories(common, "Proton*"));
                        }
                    }
                }

                foreach (var dir in toolDirs.Where(Directory.Exists))
                {
                    candidates.AddRange(Directory.EnumerateDirectories(dir));
                }
            }
            catch (Exception e)
            {
                logger.Error(e, "Failed to look for Proton versions.");
            }

            return candidates
                .Where(IsProton)
                .GroupBy(a => LinuxProc.RealPath(a) ?? a)
                .Select(a => a.First())
                .Select(a => new ProtonVersion(System.IO.Path.GetFileName(a), a))
                .OrderByDescending(a => a.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>A Proton build has a "proton" launcher script at its top level.</summary>
        public static bool IsProton(string dir) => File.Exists(System.IO.Path.Combine(dir, "proton"));
    }
}
