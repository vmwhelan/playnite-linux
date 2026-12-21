using Playnite.Common;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Playnite.Linux
{
    public enum ProgramKind
    {
        /// <summary>A program file: native, script, AppImage or Windows .exe.</summary>
        File,
        /// <summary>An installed application's desktop entry.</summary>
        Application,
        /// <summary>A Flatpak application (Linux's app store, in place of upstream's Microsoft Store apps).</summary>
        Flatpak
    }

    /// <summary>A program upstream's "Select Games to Import" window lists.</summary>
    public class FoundProgram
    {
        public string Name { get; set; }
        public string Path { get; set; }
        public string Arguments { get; set; }
        public string WorkDir { get; set; }
        public string IconPath { get; set; }
        public ProgramKind Kind { get; set; }
        public List<string> Categories { get; set; } = new();

        /// <summary>For Flatpak apps, the application id (org.example.Game).</summary>
        public string AppId { get; set; }

        public bool IsGame => Categories.Contains("Game", StringComparer.OrdinalIgnoreCase);

        /// <summary>What the list shows in its Path column.</summary>
        public string DisplayPath => Kind == ProgramKind.Flatpak ? $"Flatpak: {AppId}"
            : Arguments.IsNullOrEmpty() ? Path : $"{Path} {Arguments}";
    }

    /// <summary>
    /// Upstream's "Scan Automatically…" sources, the Linux way: program files in a folder, and installed
    /// applications from their desktop entries (upstream reads the Start menu and the Microsoft Store).
    /// </summary>
    public static class ProgramScanner
    {
        /// <summary>Upstream's file name exclusions (uninstallers, setup, redistributables, helpers).</summary>
        private static readonly Regex[] excluded = new[]
        {
            "uninst", "setup", @"unins\d+", "Config", "DXSETUP", @"vc_redist\.x64", @"vc_redist\.x86",
            @"^notification_helper\.exe$", @"^python\.exe$", @"^pythonw\.exe$", @"^zsync\.exe$", @"^zsyncmake\.exe$",
            "update", "vcredist", "crashhandler", "crashreport", "helper",
            // Linux additions: shared libraries with the execute bit, and common runtime launch helpers.
            @"\.so(\.\d+)*$", @"^crashpad_handler$", @"^chrome-sandbox$"
        }.Select(a => new Regex(a, RegexOptions.IgnoreCase | RegexOptions.Compiled)).ToArray();

        private static readonly string[] libraryLinks = { "steam://rungameid", "steam://run/", "lutris:", "heroic://launch" };

        public static bool IsExcluded(string fileName) => excluded.Any(a => a.IsMatch(fileName));

        /// <summary>
        /// Programs in a folder and its subfolders: Windows .exe files, native executables,
        /// AppImages and executable shell scripts (upstream: .exe, .lnk and .bat).
        /// </summary>
        public static List<FoundProgram> ScanFolder(string folder, CancellationToken cancelToken = default)
        {
            var result = new List<FoundProgram>();
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            };

            foreach (var file in Directory.EnumerateFiles(folder, "*", options))
            {
                cancelToken.ThrowIfCancellationRequested();
                var name = System.IO.Path.GetFileName(file);
                if (IsExcluded(name) || !IsProgram(file))
                {
                    continue;
                }

                result.Add(new FoundProgram
                {
                    Name = GuessName(file),
                    Path = file,
                    WorkDir = System.IO.Path.GetDirectoryName(file),
                    Kind = ProgramKind.File
                });
            }

            return result.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private static bool IsProgram(string path)
        {
            if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!IsExecutable(path))
            {
                return false;
            }

            return path.EndsWith(".AppImage", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".sh", StringComparison.OrdinalIgnoreCase)
                || LinuxExecutables.IsNativeExecutable(path);
        }

        private static bool IsExecutable(string path)
        {
            try
            {
                return (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>"my_game-v1.2.x86_64" → "my game v1.2".</summary>
        public static string GuessName(string path)
        {
            var name = System.IO.Path.GetFileName(path);
            foreach (var suffix in new[] { ".exe", ".AppImage", ".sh", ".x86_64", ".x86", ".bin", ".64", ".32" })
            {
                if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && name.Length > suffix.Length)
                {
                    name = name.Substring(0, name.Length - suffix.Length);
                }
            }

            name = name.Replace('_', ' ').Replace('-', ' ');
            name = Regex.Replace(name, @"\s+", " ").Trim();
            return name.IsNullOrEmpty() ? System.IO.Path.GetFileName(path) : name;
        }

        /// <summary>Folders holding desktop entries and icons, in XDG order (earlier ones win).</summary>
        public static List<string> DataDirs(string home = null, string dataHome = null, string dataDirs = null)
        {
            home ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            dataHome ??= Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            dataDirs ??= Environment.GetEnvironmentVariable("XDG_DATA_DIRS");
            var dirs = new List<string> { dataHome.IsNullOrWhiteSpace() ? System.IO.Path.Combine(home, ".local", "share") : dataHome };
            dirs.AddRange((dataDirs.IsNullOrWhiteSpace() ? "/usr/local/share:/usr/share" : dataDirs)
                .Split(':', StringSplitOptions.RemoveEmptyEntries));
            // Flatpak's exports are normally in XDG_DATA_DIRS already; add them in case the session lacks them.
            dirs.Add(System.IO.Path.Combine(home, ".local", "share", "flatpak", "exports", "share"));
            dirs.Add("/var/lib/flatpak/exports/share");
            return dirs.Select(a => a.TrimEnd('/')).Where(a => a.Length > 0).Distinct().ToList();
        }

        /// <summary>
        /// Installed applications from their desktop entries (hidden ones skipped). The first entry
        /// with a given id wins, as in the desktop's own menus.
        /// </summary>
        public static List<FoundProgram> ReadApplications(IEnumerable<string> dataDirs = null, CancellationToken cancelToken = default)
        {
            var dirs = (dataDirs ?? DataDirs()).ToList();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var result = new List<FoundProgram>();
            foreach (var dir in dirs)
            {
                var applications = System.IO.Path.Combine(dir, "applications");
                if (!Directory.Exists(applications))
                {
                    continue;
                }

                var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
                foreach (var file in Directory.EnumerateFiles(applications, "*.desktop", options))
                {
                    cancelToken.ThrowIfCancellationRequested();
                    // The desktop file id: its path under applications/, with '/' as '-'.
                    var id = System.IO.Path.GetRelativePath(applications, file).Replace('/', '-');
                    if (!seen.Add(id))
                    {
                        continue;
                    }

                    FoundProgram program;
                    try
                    {
                        program = ParseDesktopEntry(File.ReadAllText(file), dirs);
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                    {
                        continue;
                    }

                    if (program != null)
                    {
                        result.Add(program);
                    }
                }
            }

            return result.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>An application's desktop entry; null if it isn't a visible application.</summary>
        public static FoundProgram ParseDesktopEntry(string text, IEnumerable<string> iconDirs = null)
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            var inMain = false;
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#')
                {
                    continue;
                }

                if (line[0] == '[')
                {
                    inMain = line == "[Desktop Entry]";
                    continue;
                }

                var equals = line.IndexOf('=');
                if (inMain && equals > 0)
                {
                    var key = line.Substring(0, equals).Trim();
                    if (!values.ContainsKey(key))
                    {
                        values[key] = line.Substring(equals + 1).Trim();
                    }
                }
            }

            string Get(string key) => values.TryGetValue(key, out var value) ? value : null;
            bool True(string key) => string.Equals(Get(key), "true", StringComparison.OrdinalIgnoreCase);
            if (Get("Type") != "Application" || True("NoDisplay") || True("Hidden") || Get("Exec").IsNullOrWhiteSpace() || Get("Name").IsNullOrWhiteSpace())
            {
                return null;
            }

            var command = SplitExec(Get("Exec"));
            if (command.Count == 0)
            {
                return null;
            }

            var appId = Get("X-Flatpak");
            var program = command[0];
            if (!System.IO.Path.IsPathRooted(program))
            {
                program = WindowsCompat.FindInPath(program) ?? program;
            }

            // Entries whose program is gone (TryExec, or an AppImage's temporary mount from an earlier run) aren't installed.
            var tryExec = Get("TryExec");
            if ((!tryExec.IsNullOrWhiteSpace() && !File.Exists(System.IO.Path.IsPathRooted(tryExec) ? tryExec : WindowsCompat.FindInPath(tryExec) ?? string.Empty))
                || (System.IO.Path.IsPathRooted(program) && !File.Exists(program)))
            {
                return null;
            }

            // Shortcuts to games of Steam, Lutris and Heroic: those libraries import them already.
            if (command.Skip(1).Any(a => libraryLinks.Any(link => a.StartsWith(link, StringComparison.OrdinalIgnoreCase))))
            {
                return null;
            }

            return new FoundProgram
            {
                Name = Unescape(Get("Name")),
                Path = program,
                Arguments = command.Count > 1 ? JoinArguments(command.Skip(1)) : null,
                WorkDir = Get("Path").IsNullOrWhiteSpace() ? null : Get("Path"),
                IconPath = FindIcon(Get("Icon"), iconDirs),
                Categories = (Get("Categories") ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries).ToList(),
                Kind = appId.IsNullOrWhiteSpace() ? ProgramKind.Application : ProgramKind.Flatpak,
                AppId = appId.IsNullOrWhiteSpace() ? null : appId
            };
        }

        /// <summary>Arguments as one string that .NET's process start splits back into the same list.</summary>
        public static string JoinArguments(IEnumerable<string> args) => string.Join(" ", args.Select(QuoteArgument));

        private static string QuoteArgument(string arg)
        {
            if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
            {
                return arg;
            }

            var text = new StringBuilder("\"");
            var backslashes = 0;
            foreach (var c in arg)
            {
                if (c == '\\')
                {
                    backslashes++;
                    continue;
                }

                // Backslashes are literal unless they come before a quote.
                text.Append('\\', c == '"' ? backslashes * 2 + 1 : backslashes);
                backslashes = 0;
                text.Append(c);
            }

            text.Append('\\', backslashes * 2).Append('"');
            return text.ToString();
        }

        /// <summary>Desktop entry string escapes: \s \n \t \r \\.</summary>
        private static string Unescape(string value)
        {
            var text = new StringBuilder();
            for (var i = 0; i < value.Length; i++)
            {
                if (value[i] == '\\' && i + 1 < value.Length)
                {
                    i++;
                    text.Append(value[i] switch { 's' => ' ', 'n' => '\n', 't' => '\t', 'r' => '\r', _ => value[i] });
                }
                else
                {
                    text.Append(value[i]);
                }
            }

            return text.ToString();
        }

        /// <summary>
        /// An Exec line as program and arguments: string escapes first, then quoting, as the
        /// desktop entry specification has it; field codes (%f, %U...) are dropped and %% is %.
        /// </summary>
        public static List<string> SplitExec(string exec)
        {
            var value = Unescape(exec ?? string.Empty);
            var args = new List<string>();
            var current = new StringBuilder();
            var quoted = false;
            var hasArg = false;
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (quoted)
                {
                    if (c == '\\' && i + 1 < value.Length && "\"`$\\".IndexOf(value[i + 1]) >= 0)
                    {
                        current.Append(value[++i]);
                    }
                    else if (c == '"')
                    {
                        quoted = false;
                    }
                    else
                    {
                        current.Append(c);
                    }
                }
                else if (c == '"')
                {
                    quoted = true;
                    hasArg = true;
                }
                else if (c == ' ' || c == '\t')
                {
                    if (hasArg)
                    {
                        args.Add(current.ToString());
                        current.Clear();
                        hasArg = false;
                    }
                }
                else
                {
                    current.Append(c);
                    hasArg = true;
                }
            }

            if (hasArg)
            {
                args.Add(current.ToString());
            }

            var result = new List<string>();
            foreach (var arg in args)
            {
                // A whole-argument field code expands to files or URLs: nothing to pass when Playnite starts it.
                if (Regex.IsMatch(arg, "^%[fFuUdDnNickvm]$"))
                {
                    continue;
                }

                result.Add(Regex.Replace(arg, "%[fFuUdDnNickvm]", string.Empty).Replace("%%", "%"));
            }

            return result;
        }

        /// <summary>An icon file for a desktop entry's Icon value: a path, or a name looked up in the hicolor theme and pixmaps (PNG only).</summary>
        public static string FindIcon(string icon, IEnumerable<string> dataDirs = null)
        {
            if (icon.IsNullOrWhiteSpace())
            {
                return null;
            }

            if (System.IO.Path.IsPathRooted(icon))
            {
                return File.Exists(icon) && icon.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? icon : null;
            }

            var sizes = new[] { "256x256", "512x512", "128x128", "96x96", "64x64", "48x48", "32x32" };
            foreach (var dir in dataDirs ?? DataDirs())
            {
                foreach (var size in sizes)
                {
                    var path = System.IO.Path.Combine(dir, "icons", "hicolor", size, "apps", icon + ".png");
                    if (File.Exists(path))
                    {
                        return path;
                    }
                }

                var pixmap = System.IO.Path.Combine(dir, "pixmaps", icon + ".png");
                if (File.Exists(pixmap))
                {
                    return pixmap;
                }
            }

            return null;
        }
    }
}
