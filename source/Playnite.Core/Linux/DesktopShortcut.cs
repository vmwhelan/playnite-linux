using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Playnite.Linux
{
    /// <summary>
    /// Upstream's "Create Desktop Shortcut", the Linux way: a .desktop launcher on the desktop
    /// that starts the game through Playnite ("--start &lt;game id&gt;"), so play time is recorded.
    /// </summary>
    public static class DesktopShortcut
    {
        /// <summary>The desktop folder from ~/.config/user-dirs.dirs (XDG_DESKTOP_DIR), else ~/Desktop.</summary>
        public static string GetDesktopFolder(string home = null, string configHome = null)
        {
            home ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            configHome ??= Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            if (string.IsNullOrWhiteSpace(configHome))
            {
                configHome = Path.Combine(home, ".config");
            }

            var dirs = Path.Combine(configHome, "user-dirs.dirs");
            if (File.Exists(dirs))
            {
                foreach (var line in File.ReadLines(dirs))
                {
                    var match = Regex.Match(line, @"^\s*XDG_DESKTOP_DIR\s*=\s*""(.*)""");
                    if (match.Success)
                    {
                        var value = match.Groups[1].Value.Replace("$HOME", home);
                        if (Path.IsPathRooted(value))
                        {
                            return value;
                        }
                    }
                }
            }

            return Path.Combine(home, "Desktop");
        }

        /// <summary>Quotes one argument for a desktop entry's Exec key (Desktop Entry spec).</summary>
        public static string QuoteArgument(string value)
        {
            if (value.Length > 0 && !value.Any(c => char.IsWhiteSpace(c) || "\"'\\><~|&;$*?#()`".Contains(c)))
            {
                return value.Replace("%", "%%");
            }

            var escaped = new StringBuilder("\"");
            foreach (var c in value)
            {
                if (c is '"' or '`' or '$' or '\\')
                {
                    escaped.Append('\\');
                }

                escaped.Append(c);
            }

            // The file's string escaping applies first, so each quoting backslash is written twice.
            return escaped.Append('"').ToString().Replace("\\", "\\\\").Replace("%", "%%");
        }

        public static string CreateEntry(Game game, IReadOnlyList<string> command, string iconPath)
        {
            var name = SingleLine(game.Name);
            var exec = string.Join(" ", command.Concat(new[] { "--start", game.Id.ToString() }).Select(QuoteArgument));
            return string.Join("\n",
                "[Desktop Entry]",
                "Type=Application",
                $"Name={name}",
                $"Comment=Play {name} with Playnite",
                $"Exec={exec}",
                $"Icon={(iconPath != null && File.Exists(iconPath) ? iconPath : "applications-games")}",
                "Terminal=false",
                "Categories=Game;",
                "");
        }

        /// <summary>Writes the launcher (replacing one for the same game) and returns its path.</summary>
        public static string Create(Game game, IReadOnlyList<string> command, string iconPath, string folder = null)
        {
            folder ??= GetDesktopFolder();
            Directory.CreateDirectory(folder);
            var fileName = new string(SingleLine(game.Name).Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == '/' ? '_' : c).ToArray()).Trim();
            if (fileName.Length == 0)
            {
                fileName = game.Id.ToString();
            }

            var path = Path.Combine(folder, fileName + ".desktop");
            File.WriteAllText(path, CreateEntry(game, command, iconPath));
            // File managers only run launchers that are executable.
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            return path;
        }

        /// <summary>The program and arguments that start this copy of Playnite (shortcuts, autostart, Sunshine).</summary>
        public static IReadOnlyList<string> GetCommand() =>
            CommandFor(Environment.ProcessPath, typeof(object).Assembly.Location, AppContext.BaseDirectory);

        /// <summary>Where the program looks for .NET by itself (besides DOTNET_ROOT, which launchers like Sunshine don't set).</summary>
        public static readonly string[] SystemDotnetFolders = { "/usr/share/dotnet", "/usr/lib/dotnet", "/usr/lib64/dotnet" };

        /// <summary>
        /// The command for a process: "dotnet Playnite.UI.dll" for a development run; the program itself, with
        /// DOTNET_ROOT set when the .NET runtime it uses is somewhere it wouldn't find on its own (a per-user
        /// install in ~/.dotnet): started from a desktop entry, autostart or Sunshine it would otherwise just
        /// print "You must install .NET" and quit.
        /// </summary>
        public static IReadOnlyList<string> CommandFor(string processPath, string coreLibraryPath, string baseDirectory)
        {
            if (processPath != null && Path.GetFileNameWithoutExtension(processPath) == "dotnet")
            {
                return new[] { processPath, Path.Combine(baseDirectory, "Playnite.UI.dll") };
            }

            var program = processPath ?? "playnite";
            var runtimeDir = string.IsNullOrEmpty(coreLibraryPath) ? null : Path.GetDirectoryName(coreLibraryPath);
            if (runtimeDir == null || PathsEqual(runtimeDir, baseDirectory))
            {
                return new[] { program }; // self-contained: the runtime ships with the program
            }

            // .../dotnet/shared/Microsoft.NETCore.App/<version>/System.Private.CoreLib.dll
            var root = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(runtimeDir)));
            if (root == null || SystemDotnetFolders.Any(a => PathsEqual(a, root)))
            {
                return new[] { program };
            }

            return new[] { "env", $"DOTNET_ROOT={root}", program };
        }

        private static bool PathsEqual(string a, string b) =>
            string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.Ordinal);

        private static string SingleLine(string text) => Regex.Replace(text ?? string.Empty, @"[\r\n\t]+", " ").Trim();
    }

    /// <summary>Upstream's "Calculate install size": the size of the files under a folder.</summary>
    public static class InstallSize
    {
        /// <summary>Total bytes of the files below <paramref name="folder"/>; links aren't followed. Null if it doesn't exist.</summary>
        public static ulong? Calculate(string folder, CancellationToken cancelToken = default)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            {
                return null;
            }

            ulong total = 0;
            var pending = new Stack<DirectoryInfo>();
            pending.Push(new DirectoryInfo(folder));
            while (pending.Count > 0)
            {
                cancelToken.ThrowIfCancellationRequested();
                var dir = pending.Pop();
                IEnumerable<FileSystemInfo> entries;
                try
                {
                    entries = dir.EnumerateFileSystemInfos().ToList();
                }
                catch (Exception e) when (e is UnauthorizedAccessException or IOException)
                {
                    continue;
                }

                foreach (var entry in entries)
                {
                    if (entry.LinkTarget != null)
                    {
                        continue;
                    }

                    if (entry is DirectoryInfo sub)
                    {
                        pending.Push(sub);
                    }
                    else if (entry is FileInfo file)
                    {
                        total += (ulong)file.Length;
                    }
                }
            }

            return total;
        }
    }
}
