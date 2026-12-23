using Playnite.Common;
using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Playnite.Linux
{
    public enum GamescopeScaler
    {
        Auto,
        Integer,
        Fit,
        Fill,
        Stretch
    }

    public enum GamescopeFilter
    {
        Linear,
        Nearest,
        Fsr,
        Nis,
        Pixel
    }

    /// <summary>
    /// How gamescope runs: Playnite's fullscreen session, or a game. Sizes of 0 mean the display's own
    /// (output) or the output's (game).
    /// </summary>
    public class GamescopeOptions : ObservableObject
    {
        private int outputWidth;
        private int outputHeight;
        private int gameWidth;
        private int gameHeight;
        private int frameLimit;
        private GamescopeScaler scaler;
        private GamescopeFilter filter;
        private bool hdr;
        private bool adaptiveSync;
        private bool mangoApp;
        private string extraArguments;

        public int OutputWidth { get => outputWidth; set => SetValue(ref outputWidth, Math.Max(0, value)); }
        public int OutputHeight { get => outputHeight; set => SetValue(ref outputHeight, Math.Max(0, value)); }
        /// <summary>The size games render at (upscaled to the output with <see cref="Filter"/>).</summary>
        public int GameWidth { get => gameWidth; set => SetValue(ref gameWidth, Math.Max(0, value)); }
        public int GameHeight { get => gameHeight; set => SetValue(ref gameHeight, Math.Max(0, value)); }
        /// <summary>Frames per second; 0 for no limit.</summary>
        public int FrameLimit { get => frameLimit; set => SetValue(ref frameLimit, Math.Max(0, value)); }
        public GamescopeScaler Scaler { get => scaler; set => SetValue(ref scaler, value); }
        public GamescopeFilter Filter { get => filter; set => SetValue(ref filter, value); }
        public bool Hdr { get => hdr; set => SetValue(ref hdr, value); }
        public bool AdaptiveSync { get => adaptiveSync; set => SetValue(ref adaptiveSync, value); }
        /// <summary>MangoHud's overlay (gamescope's --mangoapp).</summary>
        public bool MangoApp { get => mangoApp; set => SetValue(ref mangoApp, value); }
        /// <summary>Anything else for gamescope, as typed on a command line.</summary>
        public string ExtraArguments { get => extraArguments; set => SetValue(ref extraArguments, value); }

        /// <summary>Gamescope's arguments for these options (without Extra arguments, which are added as typed).</summary>
        public List<string> ToArguments(bool hdrForGame = false)
        {
            var args = new List<string>();
            if (OutputWidth > 0 && OutputHeight > 0)
            {
                args.AddRange(new[] { "-W", OutputWidth.ToString(), "-H", OutputHeight.ToString() });
            }

            if (GameWidth > 0 && GameHeight > 0)
            {
                args.AddRange(new[] { "-w", GameWidth.ToString(), "-h", GameHeight.ToString() });
            }

            if (FrameLimit > 0)
            {
                args.AddRange(new[] { "-r", FrameLimit.ToString() });
            }

            if (Scaler != GamescopeScaler.Auto)
            {
                args.AddRange(new[] { "-S", Scaler.ToString().ToLowerInvariant() });
            }

            if (Filter != GamescopeFilter.Linear)
            {
                args.AddRange(new[] { "-F", Filter.ToString().ToLowerInvariant() });
            }

            if (Hdr || hdrForGame)
            {
                args.Add("--hdr-enabled");
            }

            if (AdaptiveSync)
            {
                args.Add("--adaptive-sync");
            }

            if (MangoApp)
            {
                args.Add("--mangoapp");
            }

            return args;
        }

        public GamescopeOptions Clone() => (GamescopeOptions)MemberwiseClone();
    }

    /// <summary>
    /// Valve's gamescope compositor: Playnite's fullscreen mode as a console-like session in it (with
    /// <see cref="GamescopeFocus"/> deciding what's on screen), and games started in it.
    /// </summary>
    public static class Gamescope
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        /// <summary>Set by the gamescope session for the Playnite inside it when it was started from a desktop.</summary>
        public const string NestedVariable = "PLAYNITE_GAMESCOPE_NESTED";

        /// <summary>A file the Playnite inside a session writes "desktop" to, asking the launcher for desktop mode afterwards.</summary>
        public const string ResultVariable = "PLAYNITE_GAMESCOPE_RESULT";

        /// <summary>The login screen's session entry (read by SDDM, GDM and Plasma's login manager).</summary>
        public const string SessionFile = "/usr/local/share/wayland-sessions/playnite-gamescope.desktop";

        public static string FindProgram() => WindowsCompat.FindInPath("gamescope");

        public static bool IsInstalled => FindProgram() != null;

        /// <summary>Playnite runs inside gamescope (it sets GAMESCOPE_WAYLAND_DISPLAY for what it starts).</summary>
        public static bool IsInside => !Environment.GetEnvironmentVariable("GAMESCOPE_WAYLAND_DISPLAY").IsNullOrEmpty();

        /// <summary>Inside a gamescope session that was started from a desktop (not the login screen).</summary>
        public static bool IsNestedSession => IsInside && Environment.GetEnvironmentVariable(NestedVariable) == "1";

        /// <summary>The settings games are started with (set by <see cref="LinuxSettings.Apply"/>).</summary>
        public static LinuxSettings Settings { get; set; }

        /// <summary>The installed gamescope's version ("3.17.0"), or null.</summary>
        public static string GetVersion()
        {
            var program = FindProgram();
            if (program == null)
            {
                return null;
            }

            try
            {
                var info = new ProcessStartInfo(program, "--version") { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
                using var process = Process.Start(info);
                var output = process.StandardError.ReadToEnd() + process.StandardOutput.ReadToEnd();
                process.WaitForExit(3000);
                var match = System.Text.RegularExpressions.Regex.Match(output, @"version\s+(\S+)");
                return match.Success ? match.Groups[1].Value : "unknown version";
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
            {
                return null;
            }
        }

        /// <summary>
        /// The arguments that start Playnite's session: Steam mode (-e), which shows only windows with an app id and
        /// lets Playnite choose which is in front; fullscreen when it's a window on a desktop.
        /// </summary>
        public static List<string> SessionArguments(GamescopeOptions options, bool nested)
        {
            var args = new List<string> { "-e" };
            if (nested)
            {
                args.Add("-f");
            }

            args.AddRange(options.ToArguments());
            args.AddRange(SplitArguments(options.ExtraArguments));
            return args;
        }

        /// <summary>A game's own choice: null to follow "Run games in gamescope", true always, false never.</summary>
        public static bool? GetGameChoice(LinuxSettings settings, Guid gameId) =>
            settings?.GamescopeGames != null && settings.GamescopeGames.TryGetValue(gameId, out var on) ? on : null;

        /// <summary>
        /// The options to start this game in gamescope with, or null to start it as it is (gamescope is off for it,
        /// or Playnite is already in a gamescope session, which is where the game will be anyway).
        /// </summary>
        public static GamescopeOptions ForGame(Game game, LinuxSettings settings = null)
        {
            settings ??= Settings;
            if (game == null || settings == null)
            {
                return null;
            }

            var wanted = GetGameChoice(settings, game.Id) ?? settings.RunGamesInGamescope;
            if (!wanted)
            {
                return null;
            }

            if (IsInside)
            {
                logger.Info($"Not starting {game.Name} in its own gamescope: Playnite is already in a gamescope session.");
                return null;
            }

            if (!IsInstalled)
            {
                throw new FileNotFoundException($"{game.Name} is set to run in gamescope, but gamescope isn't installed. Install the gamescope package, or turn it off in Settings › Gamescope.");
            }

            return settings.GamescopeGameOptions ?? new GamescopeOptions();
        }

        /// <summary>The same start, inside gamescope: gamescope [options] -- program arguments.</summary>
        public static ProcessStartInfo Wrap(ProcessStartInfo info, GamescopeOptions options, bool hdr = false)
        {
            var gamescope = new ProcessStartInfo(FindProgram() ?? "gamescope")
            {
                UseShellExecute = false,
                WorkingDirectory = info.WorkingDirectory
            };
            foreach (var pair in info.Environment)
            {
                gamescope.Environment[pair.Key] = pair.Value;
            }

            var parts = options.ToArguments(hdr).Select(Quote).ToList();
            if (!options.ExtraArguments.IsNullOrWhiteSpace())
            {
                parts.Add(options.ExtraArguments.Trim());
            }

            parts.Add("--");
            parts.Add(Quote(info.FileName));
            if (info.ArgumentList.Count > 0)
            {
                parts.AddRange(info.ArgumentList.Select(Quote));
            }
            else if (!info.Arguments.IsNullOrWhiteSpace())
            {
                parts.Add(info.Arguments);
            }

            gamescope.Arguments = string.Join(" ", parts);
            return gamescope;
        }

        /// <summary>Quotes one argument for ProcessStartInfo.Arguments.</summary>
        public static string Quote(string arg)
        {
            if (arg.Length > 0 && !arg.Any(c => char.IsWhiteSpace(c) || c == '"' || c == '\\' || c == '\''))
            {
                return arg;
            }

            return "\"" + arg.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        /// <summary>Splits typed arguments as a shell would for simple cases (spaces, double and single quotes).</summary>
        public static List<string> SplitArguments(string text)
        {
            var result = new List<string>();
            if (text.IsNullOrWhiteSpace())
            {
                return result;
            }

            var current = new System.Text.StringBuilder();
            char quote = '\0';
            var inArg = false;
            foreach (var c in text)
            {
                if (quote != '\0')
                {
                    if (c == quote)
                    {
                        quote = '\0';
                    }
                    else
                    {
                        current.Append(c);
                    }
                }
                else if (c == '"' || c == '\'')
                {
                    quote = c;
                    inArg = true;
                }
                else if (char.IsWhiteSpace(c))
                {
                    if (inArg)
                    {
                        result.Add(current.ToString());
                        current.Clear();
                        inArg = false;
                    }
                }
                else
                {
                    current.Append(c);
                    inArg = true;
                }
            }

            if (inArg)
            {
                result.Add(current.ToString());
            }

            return result;
        }

        /// <summary>The login screen's session entry, starting this Playnite's gamescope session.</summary>
        public static string SessionEntry(string programPath) =>
$@"[Desktop Entry]
Name=Playnite (Gamescope)
Comment=Playnite's fullscreen mode in gamescope, like a game console
Exec=""{programPath}"" --gamescope-session
Type=Application
DesktopNames=gamescope
";
    }

    /// <summary>
    /// Starts a game's process: Windows programs through umu/Wine, programs directly, in gamescope when the game
    /// is set to (<see cref="Gamescope.ForGame"/>). Anything else (documents, links) opens as before.
    /// </summary>
    public static class GameProcess
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        /// <param name="ownPrefix">Windows programs run in the game's own prefix (its play actions), not the shared one (emulators).</param>
        public static Process Start(Game game, string path, string arguments, string workDir, bool ownPrefix)
        {
            var info = CreateStartInfo(game, path, arguments, workDir, ownPrefix);
            if (info == null)
            {
                return ProcessStarter.StartProcess(path, arguments, workDir);
            }

            logger.Info($"Starting {game?.Name}: {info.FileName} {info.Arguments}");
            return Process.Start(info);
        }

        /// <summary>The start for a program (null for documents, folders and links); exposed for tests.</summary>
        public static ProcessStartInfo CreateStartInfo(Game game, string path, string arguments, string workDir, bool ownPrefix)
        {
            if (path.IsNullOrWhiteSpace())
            {
                throw new ArgumentNullException(nameof(path), "Cannot start process, executable path isn't specified.");
            }

            var startupPath = path.Contains("..") ? Path.GetFullPath(path) : path;
            ProcessStartInfo info;
            if (WindowsCompat.IsWindowsProgram(startupPath) && File.Exists(startupPath))
            {
                info = WindowsCompat.CreateStartInfo(ownPrefix ? game : null, startupPath, arguments, workDir);
            }
            else if (File.Exists(startupPath) && ProcessStarter.IsExecutableFile(startupPath))
            {
                info = new ProcessStartInfo(startupPath)
                {
                    Arguments = arguments ?? string.Empty,
                    UseShellExecute = false,
                    WorkingDirectory = workDir.IsNullOrEmpty() ? Path.GetDirectoryName(startupPath) : workDir
                };
            }
            else
            {
                return null;
            }

            var gamescope = Gamescope.ForGame(game);
            return gamescope == null ? info : Gamescope.Wrap(info, gamescope, game.EnableSystemHdr);
        }
    }
}
