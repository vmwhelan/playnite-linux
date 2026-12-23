using NUnit.Framework;
using Playnite.Linux;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace Playnite.Tests.Linux
{
    [TestFixture]
    public class GamescopeTests
    {
        private string tempDir;

        [SetUp]
        public void SetUp()
        {
            tempDir = Path.Combine(Path.GetTempPath(), "pn-gamescope-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(tempDir, true);
        }

        [Test]
        public void OptionsBecomeGamescopeArguments()
        {
            Assert.That(new GamescopeOptions().ToArguments(), Is.Empty, "defaults: the display's size, no limits");
            var options = new GamescopeOptions
            {
                OutputWidth = 1920, OutputHeight = 1080, GameWidth = 1280, GameHeight = 720, FrameLimit = 60,
                Scaler = GamescopeScaler.Fit, Filter = GamescopeFilter.Fsr, AdaptiveSync = true, MangoApp = true
            };
            Assert.That(options.ToArguments(), Is.EqualTo(new[] { "-W", "1920", "-H", "1080", "-w", "1280", "-h", "720", "-r", "60", "-S", "fit", "-F", "fsr", "--adaptive-sync", "--mangoapp" }));
            Assert.That(options.ToArguments(hdrForGame: true), Does.Contain("--hdr-enabled"), "a game's own HDR setting turns HDR on");
            Assert.That(new GamescopeOptions { OutputWidth = 1920 }.ToArguments(), Is.Empty, "half a size is ignored");
        }

        [Test]
        public void SessionRunsInSteamMode()
        {
            var options = new GamescopeOptions { FrameLimit = 60, ExtraArguments = "--force-grab-cursor -O 'DP-1'" };
            Assert.That(Gamescope.SessionArguments(options, nested: false), Is.EqualTo(new[] { "-e", "-r", "60", "--force-grab-cursor", "-O", "DP-1" }));
            Assert.That(Gamescope.SessionArguments(options, nested: true).Take(2), Is.EqualTo(new[] { "-e", "-f" }), "fullscreen on a desktop");
        }

        [Test]
        public void WrapsAStartInGamescope()
        {
            var info = new ProcessStartInfo("/games/My Game/run.sh") { Arguments = "--level \"two words\"", WorkingDirectory = "/games/My Game", UseShellExecute = false };
            info.Environment["WINEPREFIX"] = "/prefix";
            var wrapped = Gamescope.Wrap(info, new GamescopeOptions { FrameLimit = 30, ExtraArguments = "--expose-wayland" }, hdr: true);
            Assert.That(Path.GetFileName(wrapped.FileName), Is.EqualTo("gamescope"));
            Assert.That(wrapped.Arguments, Is.EqualTo("-r 30 --hdr-enabled --expose-wayland -- \"/games/My Game/run.sh\" --level \"two words\""));
            Assert.That(wrapped.WorkingDirectory, Is.EqualTo("/games/My Game"));
            Assert.That(wrapped.Environment["WINEPREFIX"], Is.EqualTo("/prefix"));

            var list = new ProcessStartInfo("umu-run");
            list.ArgumentList.Add("C:\\Game.exe");
            Assert.That(Gamescope.Wrap(list, new GamescopeOptions()).Arguments, Is.EqualTo("-- umu-run \"C:\\\\Game.exe\""));
        }

        [Test]
        public void GamesFollowTheSettingUnlessTheyChoose()
        {
            if (Gamescope.IsInside)
            {
                Assert.Ignore("These tests run inside gamescope, where games never get their own.");
            }

            var settings = new LinuxSettings();
            var game = new Game("Test") { Id = Guid.NewGuid() };
            var other = new Game("Other") { Id = Guid.NewGuid() };
            Assert.IsNull(Gamescope.ForGame(game, settings), "off by default");
            settings.GamescopeGames[game.Id] = true;
            if (!Gamescope.IsInstalled)
            {
                Assert.Throws<FileNotFoundException>(() => Gamescope.ForGame(game, settings), "set to gamescope without it installed says so");
                return;
            }

            Assert.IsNotNull(Gamescope.ForGame(game, settings), "a game can always run in it");
            settings.RunGamesInGamescope = true;
            settings.GamescopeGames[other.Id] = false;
            Assert.IsNotNull(Gamescope.ForGame(new Game("Any") { Id = Guid.NewGuid() }, settings), "all games when switched on");
            Assert.IsNull(Gamescope.ForGame(other, settings), "a game can opt out");
        }

        [Test]
        public void StartsProgramsOfGamesInGamescope()
        {
            if (!Gamescope.IsInstalled || Gamescope.IsInside)
            {
                Assert.Ignore("gamescope isn't installed (or these tests run inside it).");
            }

            var program = Path.Combine(tempDir, "game.sh");
            File.WriteAllText(program, "#!/bin/sh\n");
            File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var settings = new LinuxSettings { RunGamesInGamescope = true, GamescopeGameOptions = new GamescopeOptions { FrameLimit = 40 } };
            var previous = Gamescope.Settings;
            Gamescope.Settings = settings;
            try
            {
                var game = new Game("Test") { Id = Guid.NewGuid() };
                var info = GameProcess.CreateStartInfo(game, program, "-x", null, true);
                Assert.That(Path.GetFileName(info.FileName), Is.EqualTo("gamescope"));
                Assert.That(info.Arguments, Is.EqualTo($"-r 40 -- {program} -x"));
                Assert.That(info.WorkingDirectory, Is.EqualTo(tempDir));
                Assert.IsNull(GameProcess.CreateStartInfo(game, "https://example.com", null, null, true), "links open as before");
                settings.RunGamesInGamescope = false;
                Assert.That(GameProcess.CreateStartInfo(game, program, "-x", null, true).FileName, Is.EqualTo(program));
            }
            finally
            {
                Gamescope.Settings = previous;
            }
        }

        [Test]
        public void SplitsTypedArguments()
        {
            Assert.That(Gamescope.SplitArguments(" -a  \"b c\" 'd e' f\"g h\" "), Is.EqualTo(new[] { "-a", "b c", "d e", "fg h" }));
            Assert.That(Gamescope.SplitArguments(null), Is.Empty);
        }

        [Test]
        public void SessionEntryStartsTheSession()
        {
            var entry = Gamescope.SessionEntry("/home/me/.local/opt/playnite/Playnite.UI");
            Assert.That(entry, Does.Contain("Exec=\"/home/me/.local/opt/playnite/Playnite.UI\" --gamescope-session"));
            Assert.That(entry, Does.Contain("Name=Playnite (Gamescope)"));
        }

        /// <summary>
        /// A real gamescope in Steam mode, headless: a "Playnite" window (this process) and a "game" window (another
        /// process id) get tagged, and what's in front follows <see cref="GamescopeFocus.GameInFront"/>.
        /// </summary>
        [Test]
        public void DecidesWhatGamescopeShows()
        {
            if (!Gamescope.IsInstalled)
            {
                Assert.Ignore("gamescope isn't installed.");
            }

            var displayFile = Path.Combine(tempDir, "display");
            var info = new ProcessStartInfo(Gamescope.FindProgram()) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
            foreach (var arg in new[] { "-e", "--backend", "headless", "-W", "640", "-H", "480", "--", "sh", "-c", $"echo $DISPLAY > '{displayFile}'; sleep 60" })
            {
                info.ArgumentList.Add(arg);
            }

            using var gamescope = Process.Start(info);
            gamescope.OutputDataReceived += (_, _) => { };
            gamescope.ErrorDataReceived += (_, _) => { };
            gamescope.BeginOutputReadLine();
            gamescope.BeginErrorReadLine();
            GamescopeFocus focus = null;
            var display = IntPtr.Zero;
            try
            {
                Assert.That(WaitFor(() => File.Exists(displayFile) && File.ReadAllText(displayFile).Trim().Length > 0, 20000), "gamescope started");
                var name = File.ReadAllText(displayFile).Trim();
                display = X.XOpenDisplay(name);
                if (display == IntPtr.Zero)
                {
                    Assert.Ignore($"gamescope's display {name} can't be opened from here.");
                }

                var root = X.XDefaultRootWindow(display);
                var pidAtom = X.XInternAtom(display, "_NET_WM_PID", false);
                var focusedApp = X.XInternAtom(display, "GAMESCOPE_FOCUSED_APP", false);
                ulong Window(uint pid)
                {
                    var window = X.XCreateSimpleWindow(display, root, 0, 0, 640, 480, 0, 0, 0);
                    X.SetCardinals(display, window, pidAtom, new[] { pid });
                    X.XMapWindow(display, window);
                    X.XSync(display, false);
                    return window;
                }

                uint? Focused() => X.GetCardinals(display, root, focusedApp).Cast<uint?>().FirstOrDefault();

                var playnite = Window((uint)Environment.ProcessId);
                var tagged = new List<(ulong, uint)>();
                focus = GamescopeFocus.Start(name);
                Assert.IsNotNull(focus, "focus control started");
                focus.WindowTagged += (w, id) => { lock (tagged) tagged.Add((w, id)); };
                Assert.That(WaitFor(() => Focused() == GamescopeFocus.PlayniteAppId), $"Playnite's window is shown ({Focused()})");

                var game = Window(1);
                Assert.That(WaitFor(() => { lock (tagged) return tagged.Contains((game, GamescopeFocus.GameAppId)); }), "a new window of another process is tagged as the game's");
                Thread.Sleep(300);
                Assert.That(Focused(), Is.EqualTo(GamescopeFocus.PlayniteAppId), "Playnite stays in front until a game runs");

                focus.GameInFront = true;
                Assert.That(WaitFor(() => Focused() == GamescopeFocus.GameAppId), $"the game comes to the front ({Focused()})");
                focus.GameInFront = false;
                Assert.That(WaitFor(() => Focused() == GamescopeFocus.PlayniteAppId), "and Playnite when asked (Guide button)");
                focus.GameInFront = true;
                Assert.That(WaitFor(() => Focused() == GamescopeFocus.GameAppId), "back to the game");
                X.XDestroyWindow(display, game);
                X.XSync(display, false);
                Assert.That(WaitFor(() => Focused() == GamescopeFocus.PlayniteAppId), "Playnite again when the game's window closes");
                X.XDestroyWindow(display, playnite);
            }
            finally
            {
                focus?.Dispose();
                if (display != IntPtr.Zero)
                {
                    X.XCloseDisplay(display);
                }

                try
                {
                    gamescope.Kill(true);
                }
                catch (InvalidOperationException)
                {
                }
            }
        }

        private static bool WaitFor(Func<bool> condition, int ms = 5000)
        {
            var until = DateTime.UtcNow.AddMilliseconds(ms);
            while (DateTime.UtcNow < until)
            {
                if (condition())
                {
                    return true;
                }

                Thread.Sleep(50);
            }

            return condition();
        }
    }
}
