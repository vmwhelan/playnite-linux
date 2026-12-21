using System;
using System.IO;

namespace Playnite.Linux
{
    /// <summary>
    /// Upstream's "start on boot", the Linux way: an XDG autostart entry
    /// (~/.config/autostart/playnite.desktop) that desktop sessions run at login.
    /// </summary>
    public static class Autostart
    {
        public const string FileName = "playnite.desktop";

        public static string FilePath
        {
            get
            {
                var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
                if (string.IsNullOrWhiteSpace(config))
                {
                    config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
                }

                return Path.Combine(config, "autostart", FileName);
            }
        }

        public static bool IsEnabled(string path = null) => File.Exists(path ?? FilePath);

        /// <summary>The command that starts this copy of Playnite.</summary>
        public static string GetCommand()
        {
            var process = Environment.ProcessPath;
            if (process != null && Path.GetFileNameWithoutExtension(process) == "dotnet")
            {
                // Started as "dotnet Playnite.UI.dll" (a development build).
                return $"\"{process}\" \"{Path.Combine(AppContext.BaseDirectory, "Playnite.UI.dll")}\"";
            }

            return $"\"{process}\"";
        }

        public static string CreateEntry(string command)
        {
            return string.Join("\n",
                "[Desktop Entry]",
                "Type=Application",
                "Name=Playnite",
                "Comment=Game library manager",
                $"Exec={command}",
                "Terminal=false",
                "X-GNOME-Autostart-enabled=true",
                "");
        }

        /// <summary>Adds or removes the autostart entry.</summary>
        public static void Set(bool enabled, string command = null, string path = null)
        {
            path ??= FilePath;
            if (enabled)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, CreateEntry(command ?? GetCommand()));
            }
            else if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
