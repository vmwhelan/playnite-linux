using System;
using System.Reflection;

namespace Playnite
{
    /// <summary>
    /// Linux port: version info only. Upstream's self-updater downloaded Windows
    /// installers; on Linux updates come from the package manager or Flatpak.
    /// </summary>
    public static class Updater
    {
        public static Version CurrentVersion { get; } =
            typeof(Updater).Assembly.GetName().Version ?? new Version(10, 0);
    }
}
