using Playnite.Linux;
using System;
using System.Diagnostics;
using System.IO;

namespace Playnite.UI.Services
{
    /// <summary>
    /// "--gamescope-session": runs Playnite's fullscreen mode inside gamescope, like a game console. From the login
    /// screen gamescope takes the whole display; started from a desktop it's a fullscreen window there, and
    /// "Switch to Desktop Mode" inside it ends it and brings back the desktop window.
    /// </summary>
    internal static class GamescopeSession
    {
        /// <summary>Runs the session and returns the exit code; -1 when already inside gamescope (start normally).</summary>
        public static int Run(StartupOptions options)
        {
            if (Gamescope.IsInside)
            {
                return -1;
            }

            var program = Gamescope.FindProgram();
            if (program == null)
            {
                Console.Error.WriteLine("gamescope isn't installed: install the gamescope package to use Playnite's gamescope session.");
                return 1;
            }

            var settings = PlayniteSession.PrepareEnvironment(options);
            var logger = Playnite.SDK.LogManager.GetLogger();
            var nested = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"))
                || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"));
            var result = Path.Combine(RuntimeDir(), $"playnite-gamescope-{Environment.ProcessId}.result");
            var info = new ProcessStartInfo(program) { UseShellExecute = false };
            foreach (var arg in Gamescope.SessionArguments(settings.Linux.GamescopeSession ?? new GamescopeOptions(), nested))
            {
                info.ArgumentList.Add(arg);
            }

            info.ArgumentList.Add("--");
            foreach (var arg in PlayniteArguments(options, "--fullscreen"))
            {
                info.ArgumentList.Add(arg);
            }

            info.Environment[Gamescope.NestedVariable] = nested ? "1" : "0";
            info.Environment[Gamescope.ResultVariable] = result;
            logger.Info($"Starting the gamescope session{(nested ? " on the desktop" : "")}: {program} {string.Join(" ", info.ArgumentList)}");
            int exitCode;
            using (var gamescope = Process.Start(info))
            {
                gamescope.WaitForExit();
                exitCode = gamescope.ExitCode;
            }

            var wantsDesktop = File.Exists(result) && File.ReadAllText(result).Trim() == "desktop";
            File.Delete(result);
            logger.Info($"The gamescope session ended ({exitCode}){(wantsDesktop ? ", back to desktop mode" : "")}.");
            if (nested && wantsDesktop)
            {
                var desktop = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false };
                foreach (var arg in PlayniteArguments(options, "--desktop"))
                {
                    desktop.ArgumentList.Add(arg);
                }

                desktop.ArgumentList.RemoveAt(0);
                Process.Start(desktop)?.Dispose();
            }

            return 0;
        }

        /// <summary>Starts the session from desktop mode: its Playnite takes over from this one.</summary>
        public static void StartFromDesktop()
        {
            var info = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false };
            info.ArgumentList.Add("--gamescope-session");
            if (!string.IsNullOrEmpty(StartupOptions.Current.UserDataDir))
            {
                info.ArgumentList.Add("--user-data-dir");
                info.ArgumentList.Add(StartupOptions.Current.UserDataDir);
            }

            Process.Start(info)?.Dispose();
        }

        /// <summary>Asks the launcher (when started from a desktop) to bring back desktop mode once this Playnite exits.</summary>
        public static bool RequestDesktop()
        {
            var result = Environment.GetEnvironmentVariable(Gamescope.ResultVariable);
            if (!Gamescope.IsNestedSession || string.IsNullOrEmpty(result))
            {
                return false;
            }

            File.WriteAllText(result, "desktop");
            return true;
        }

        private static string[] PlayniteArguments(StartupOptions options, string mode) =>
            string.IsNullOrEmpty(options.UserDataDir)
                ? new[] { Environment.ProcessPath, mode }
                : new[] { Environment.ProcessPath, mode, "--user-data-dir", options.UserDataDir };

        private static string RuntimeDir()
        {
            var runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
            return !string.IsNullOrWhiteSpace(runtime) && Directory.Exists(runtime) ? runtime : Path.GetTempPath();
        }
    }
}
