using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Playnite.Linux
{
    public enum WindowsRunner
    {
        /// <summary>umu-run when installed, otherwise wine.</summary>
        Auto,
        /// <summary>umu-launcher: Proton in the Steam Linux Runtime container.</summary>
        Umu,
        /// <summary>The system wine.</summary>
        Wine
    }

    /// <summary>
    /// Runs Windows programs (.exe/.bat/.msi) through umu-launcher or Wine.
    /// Both are external programs (GPL-3.0/LGPL); they are only executed, never linked,
    /// so this project stays MIT.
    /// </summary>
    public static class WindowsCompat
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private static readonly string[] windowsExtensions = { ".exe", ".bat", ".msi" };

        public static WindowsRunner Runner { get; set; } = WindowsRunner.Auto;

        /// <summary>
        /// PROTONPATH passed to umu-run: a Proton directory, or "GE-Proton" to let umu
        /// download and update the latest Proton GE itself.
        /// </summary>
        public static string ProtonPath { get; set; } = DefaultProtonPath;

        public const string DefaultProtonPath = "GE-Proton";

        public static bool IsWindowsProgram(string path)
        {
            return !path.IsNullOrEmpty() && windowsExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Per-game Wine prefix: {data}/prefixes/{game id}. Null game: shared default prefix.</summary>
        public static string GetPrefixPath(Game game)
        {
            return Path.Combine(PlaynitePaths.ConfigRootPath, "prefixes", game == null ? "default" : game.Id.ToString());
        }

        public static string FindInPath(string program)
        {
            var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            foreach (var dir in path.Split(':', StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = Path.Combine(dir, program);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        public static WindowsRunner ResolveRunner()
        {
            if (Runner != WindowsRunner.Auto)
            {
                return Runner;
            }

            return FindInPath("umu-run") != null ? WindowsRunner.Umu : WindowsRunner.Wine;
        }

        /// <summary>Builds the start info for a Windows program; exposed for tests.</summary>
        public static ProcessStartInfo CreateStartInfo(Game game, string programPath, string arguments, string workDir)
        {
            var runner = ResolveRunner();
            var runnerExe = runner == WindowsRunner.Umu ? "umu-run" : "wine";
            if (FindInPath(runnerExe) == null)
            {
                throw new FileNotFoundException(
                    $"Cannot start Windows program {programPath}: {runnerExe} isn't installed. Install umu-launcher (recommended) or wine.");
            }

            var prefix = GetPrefixPath(game);
            Directory.CreateDirectory(prefix);

            var info = new ProcessStartInfo(runnerExe)
            {
                UseShellExecute = false,
                WorkingDirectory = !workDir.IsNullOrEmpty() ? workDir : Path.GetDirectoryName(programPath)
            };

            var ext = Path.GetExtension(programPath).ToLowerInvariant();
            var quoted = $"\"{programPath}\"";
            var target = ext switch
            {
                ".msi" => $"msiexec /i {quoted}",
                ".bat" => $"cmd /c {quoted}",
                _ => quoted
            };
            info.Arguments = arguments.IsNullOrWhiteSpace() ? target : $"{target} {arguments}";
            info.Environment["WINEPREFIX"] = prefix;

            if (runner == WindowsRunner.Umu)
            {
                // GAMEID selects protonfixes from the umu database; "umu-default" means none.
                info.Environment["GAMEID"] = "umu-default";
                if (!ProtonPath.IsNullOrEmpty())
                {
                    info.Environment["PROTONPATH"] = ProtonPath;
                }
            }

            return info;
        }

        public static Process Start(Game game, string programPath, string arguments, string workDir)
        {
            var info = CreateStartInfo(game, programPath, arguments, workDir);
            logger.Info($"Starting Windows program via {info.FileName}: {info.Arguments} (prefix {info.Environment["WINEPREFIX"]})");
            return Process.Start(info);
        }
    }
}
