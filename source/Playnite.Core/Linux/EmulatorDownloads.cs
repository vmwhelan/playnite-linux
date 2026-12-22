using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Playnite.Linux
{
    /// <summary>One emulator under a platform in Download Emulators.</summary>
    public class DownloadableEmulator
    {
        public string Id { get; init; }
        public string Name { get; init; }
        public string Platform { get; init; }
        public string Website { get; init; }
        /// <summary>Flathub app id, when the emulator is on Flathub.</summary>
        public string FlatpakId { get; init; }
        /// <summary>Playnite knows how to find and run its Linux build.</summary>
        public bool HasLinuxBuild { get; init; }
        /// <summary>"Flatpak", "installed" (PATH/AppImage), or null when not found on this computer.</summary>
        public string Installed { get; init; }

        public bool IsInstalled => Installed != null;

        /// <summary>The Flathub page.</summary>
        public string FlathubUrl => FlatpakId == null ? null : $"https://flathub.org/apps/{FlatpakId}";

        /// <summary>The software centre's page (KDE Discover, GNOME Software): opens it ready to install.</summary>
        public string AppStreamUrl => FlatpakId == null ? null : $"appstream://{FlatpakId}";
    }

    /// <summary>
    /// Upstream's Library › Configure Emulators › Download Emulators: the emulators each platform can use, with links to
    /// get them. Here it also says which have a Linux build Playnite can run, which are on Flathub, and which this
    /// computer already has.
    /// </summary>
    public static class EmulatorDownloads
    {
        public static List<DownloadableEmulator> List(IEnumerable<EmulatedPlatform> platforms, IList<EmulatorDefinition> definitions,
            IEnumerable<DetectedEmulator> detected, bool linuxOnly)
        {
            var byId = definitions.Where(a => a.Id != null).GroupBy(a => a.Id).ToDictionary(a => a.Key, a => a.First());
            var installed = new Dictionary<string, string>();
            foreach (var found in detected ?? Enumerable.Empty<DetectedEmulator>())
            {
                var how = found.Source == EmulatorSource.Flatpak ? "Flatpak" : "installed";
                if (!installed.TryGetValue(found.DefinitionId, out var existing) || existing == "Flatpak")
                {
                    installed[found.DefinitionId] = how;
                }
            }

            var result = new List<DownloadableEmulator>();
            foreach (var platform in platforms.Where(a => a.Emulators?.Count > 0).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                foreach (var id in platform.Emulators.Distinct())
                {
                    if (!byId.TryGetValue(id, out var definition))
                    {
                        continue;
                    }

                    LinuxEmulators.Known.TryGetValue(id, out var linux);
                    if (linuxOnly && linux == null)
                    {
                        continue;
                    }

                    result.Add(new DownloadableEmulator
                    {
                        Id = id,
                        Name = definition.Name,
                        Platform = platform.Name,
                        Website = definition.Website,
                        FlatpakId = string.IsNullOrEmpty(linux?.Flatpak) ? null : linux.Flatpak,
                        HasLinuxBuild = linux != null,
                        Installed = installed.TryGetValue(id, out var how) ? how : null
                    });
                }
            }

            return result;
        }
    }
}
