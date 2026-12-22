using NUnit.Framework;
using Playnite.Common;
using Playnite.Emulators;
using Playnite.Linux;
using Playnite.Scripting;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite.Tests.Linux
{
    /// <summary>
    /// Linux counterparts of upstream tests that use Windows paths, plus tests for
    /// the Linux-only code in Playnite.Core/Linux and Playnite.Core/Scripting.
    /// </summary>
    [TestFixture]
    public class LinuxPathsTests
    {
        [Test]
        public void IsFullPathTest()
        {
            Assert.IsTrue(Paths.IsFullPath("/home/user/games/game.sh"));
            Assert.IsFalse(Paths.IsFullPath("games/game.sh"));
            Assert.IsFalse(Paths.IsFullPath("./game.sh"));
            Assert.IsFalse(Paths.IsFullPath(""));
        }

        [Test]
        public void FixSeparatorsConvertsWindowsSeparatorsTest()
        {
            Assert.AreEqual("/games/Albion/DOSBOX/dosbox", Paths.FixSeparators(@"\games\Albion\\DOSBOX/dosbox"));
            Assert.AreEqual("/games/a/b", Paths.FixSeparators("/games//a/b"));
        }

        [Test]
        public void AreEqualIsCaseSensitiveTest()
        {
            Assert.IsTrue(Paths.AreEqual("/games/Test", "/games/Test/"));
            Assert.IsTrue(Paths.AreEqual("/games/a/../Test", "/games/Test"));
            Assert.IsFalse(Paths.AreEqual("/games/Test", "/games/test"));
        }

        [Test]
        public void MatchesFilePatternTest()
        {
            Assert.IsTrue(Paths.MathcesFilePattern("/roms/aa.txt", "*.txt"));
            Assert.IsTrue(Paths.MathcesFilePattern("/roms/aa.txt", "*.TXT"));
            Assert.IsFalse(Paths.MathcesFilePattern("/roms/aa.txt", "*.doc"));
            Assert.IsTrue(Paths.MathcesFilePattern("/roms/aa.txt", "*.doc;*.txt"));
            Assert.IsTrue(Paths.MathcesFilePattern("/roms/sub/aa.txt", "/roms/*"));
            Assert.IsFalse(Paths.MathcesFilePattern("/roms/aa.txt", "/other/*"));
        }

        [Test]
        public void ValidFilePathWithoutExtensionTest()
        {
            Assert.IsTrue(Paths.IsValidFilePath("/usr/bin/supertuxkart"));
            Assert.IsFalse(Paths.IsValidFilePath(""));
        }

        [Test]
        public void GetCommonDirectoryTest()
        {
            Assert.AreEqual("/games/", Paths.GetCommonDirectory(new[] { "/games/a/1.iso", "/games/b/2.iso" }));
        }

        [Test]
        public void GetFinalPathNameResolvesSymlinksTest()
        {
            using var temp = TempDirectory.Create();
            var target = Path.Combine(temp.TempPath, "real");
            var link = Path.Combine(temp.TempPath, "link");
            Directory.CreateDirectory(target);
            Directory.CreateSymbolicLink(link, target);
            Assert.AreEqual(target, Paths.GetFinalPathName(link));
        }
    }

    [TestFixture]
    public class LinuxScannedGameTests
    {
        [Test]
        public void ImportWithRelativeEmulatorPathsTest()
        {
            var scannedGame = new ScannedGame
            {
                Roms = new ObservableCollection<ScannedRom>
                {
                    new ScannedRom("/emudir/rom1name.iso"),
                    new ScannedRom("/emudir/games/rom2name.iso")
                },
                SourceEmulator = new Emulator { InstallDir = "/emudir/" },
                SourceConfig = new GameScannerConfig { ImportWithRelativePaths = true }
            };

            var newGame = scannedGame.ToGame();
            Assert.AreEqual("{EmulatorDir}/", newGame.InstallDirectory);
            Assert.AreEqual("{InstallDir}/rom1name.iso", newGame.Roms[0].Path);
            Assert.AreEqual("{InstallDir}/games/rom2name.iso", newGame.Roms[1].Path);
        }
    }

    [TestFixture]
    public class LinuxProcTests
    {
        [Test]
        public void WinePathToUnixUsesDosDevicesTest()
        {
            using var temp = TempDirectory.Create();
            var prefix = Path.Combine(temp.TempPath, "pfx");
            var driveC = Path.Combine(prefix, "drive_c");
            var games = Path.Combine(temp.TempPath, "games");
            Directory.CreateDirectory(Path.Combine(prefix, "dosdevices"));
            Directory.CreateDirectory(driveC);
            Directory.CreateDirectory(games);
            Directory.CreateSymbolicLink(Path.Combine(prefix, "dosdevices", "c:"), "../drive_c");
            Directory.CreateSymbolicLink(Path.Combine(prefix, "dosdevices", "d:"), games);

            Assert.AreEqual(Path.Combine(driveC, "Program Files/Game/game.exe"),
                LinuxProc.WinePathToUnix(@"C:\Program Files\Game\game.exe", prefix));
            Assert.AreEqual(Path.Combine(games, "Witcher/witcher.exe"),
                LinuxProc.WinePathToUnix(@"D:\Witcher\witcher.exe", prefix));
            // Z: maps to / even when the prefix has no dosdevices link for it.
            Assert.AreEqual("/home/user/game.exe", LinuxProc.WinePathToUnix(@"Z:\home\user\game.exe", prefix));
            Assert.AreEqual("/already/unix", LinuxProc.WinePathToUnix("/already/unix", prefix));
        }

        [Test]
        public void WinePrefixFromEnvironmentTest()
        {
            Assert.AreEqual("/p", LinuxProc.GetWinePrefix(new Dictionary<string, string> { ["WINEPREFIX"] = "/p" }));
            Assert.AreEqual("/compat/123/pfx", LinuxProc.GetWinePrefix(new Dictionary<string, string> { ["STEAM_COMPAT_DATA_PATH"] = "/compat/123" }));
            Assert.AreEqual("/home/u/.wine", LinuxProc.GetWinePrefix(new Dictionary<string, string> { ["HOME"] = "/home/u" }));
        }

        [Test]
        public void ProcessInfoTest()
        {
            using var proc = Process.Start(new ProcessStartInfo("sleep", "30") { UseShellExecute = false });
            try
            {
                Assert.IsTrue(proc.TryGetParentId(out var parent));
                Assert.AreEqual(Environment.ProcessId, parent);
                Assert.IsTrue(proc.TryGetMainModuleFileName(out var exe));
                StringAssert.EndsWith("/sleep", exe);
                // Just after it starts, /proc can still show an empty command line: give it a moment.
                var commandLine = proc.GetCommandLine();
                for (var i = 0; i < 50 && string.IsNullOrEmpty(commandLine); i++)
                {
                    System.Threading.Thread.Sleep(20);
                    commandLine = proc.GetCommandLine();
                }

                StringAssert.Contains("sleep 30", commandLine);
                Assert.IsTrue(LinuxProc.IsOwnedByCurrentUser(proc.Id));
            }
            finally
            {
                proc.Kill();
            }
        }

        [Test]
        public void MonitorProcessTreeFollowsChildrenTest()
        {
            // The shell exits immediately after starting sleep in the background;
            // tracking must follow the child, like a launcher starting a game.
            using var shell = Process.Start(new ProcessStartInfo("sh", "-c \"sleep 2 & sleep 0.5\"") { UseShellExecute = false });
            var monitor = new MonitorProcessTree(shell.Id);
            // The monitor learns children while their parent runs (Playnite checks every second); on a busy
            // machine the shell may not have started sleep yet, so check until it has.
            var children = $"/proc/{shell.Id}/task/{shell.Id}/children";
            for (var i = 0; i < 100 && (!File.Exists(children) || File.ReadAllText(children).Trim().Length == 0); i++)
            {
                Thread.Sleep(10);
            }

            Assert.IsTrue(monitor.IsProcessTreeRunning());
            shell.WaitForExit();
            Assert.IsTrue(monitor.IsProcessTreeRunning(), "child sleep should still be tracked");
            Thread.Sleep(2500);
            Assert.IsFalse(monitor.IsProcessTreeRunning());
        }

        [Test]
        public void FindExecutablesTest()
        {
            using var temp = TempDirectory.Create();
            var exe = Path.Combine(temp.TempPath, "game.exe");
            var elf = Path.Combine(temp.TempPath, "bin", "game.x86_64");
            var script = Path.Combine(temp.TempPath, "start.sh");
            Directory.CreateDirectory(Path.GetDirectoryName(elf));
            File.WriteAllText(exe, "MZ");
            File.Copy("/bin/true", elf);
            File.WriteAllText(script, "#!/bin/sh\n");
            File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserExecute);

            var found = LinuxExecutables.FindExecutables(temp.TempPath);
            CollectionAssert.AreEquivalent(new[] { exe, elf }, found);
        }
    }

    [TestFixture]
    public class ShellScriptRuntimeTests
    {
        [Test]
        public void VariablesBecomeEnvironmentTest()
        {
            using var runtime = new ShellScriptRuntime("test");
            var game = new Game("My Game") { InstallDirectory = "/games/my game" };
            var output = runtime.Execute(
                "echo \"$PLAYNITE_GAME_NAME|$PLAYNITE_GAME_INSTALL_DIR|$PLAYNITE_SELECTED_ROM_FILE|$PLAYNITE_IS_PLAY_ACTION\"",
                null,
                new Dictionary<string, object>
                {
                    { "Game", game },
                    { "SelectedRomFile", "/roms/a.iso" },
                    { "IsPlayAction", true },
                    { "PlayniteApi", new object() }
                });
            Assert.AreEqual("My Game|/games/my game|/roms/a.iso|True", output);
        }

        [Test]
        public void NonZeroExitThrowsWithStderrTest()
        {
            using var runtime = new ShellScriptRuntime("test");
            var exc = Assert.Throws<ScriptRuntimeException>(() => runtime.Execute("echo broken >&2; exit 3"));
            Assert.AreEqual(3, exc.ExitCode);
            Assert.AreEqual("broken", exc.Message);
        }

        [Test]
        public void WorkingDirectoryTest()
        {
            using var runtime = new ShellScriptRuntime("test");
            Assert.AreEqual("/tmp", runtime.Execute("pwd", "/tmp"));
        }

        [Test]
        public void CancelTokenStopsScriptTest()
        {
            using var runtime = new ShellScriptRuntime("test");
            using var cts = new CancellationTokenSource();
            var watch = Stopwatch.StartNew();
            var task = Task.Run(() =>
            {
                try
                {
                    runtime.Execute("sleep 30", null, new Dictionary<string, object> { { "CancelToken", cts.Token } });
                }
                catch (ScriptRuntimeException)
                {
                    // Killed: non-zero exit is expected.
                }
            });
            Thread.Sleep(300);
            cts.Cancel();
            Assert.IsTrue(task.Wait(5000), "script should stop after cancel");
            Assert.Less(watch.Elapsed.TotalSeconds, 10);
        }
    }

    [TestFixture]
    public class LinuxLocalizationTests
    {
        [Test]
        public void ParseAndFallbackTest()
        {
            using var temp = TempDirectory.Create();
            var file = Path.Combine(temp.TempPath, "test.xaml");
            File.WriteAllText(file, @"<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
    xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" xmlns:sys=""clr-namespace:System;assembly=mscorlib"">
    <sys:String x:Key=""LOCOne"">One</sys:String>
    <sys:String x:Key=""LOCEmpty""></sys:String>
</ResourceDictionary>");
            var strings = Localization.ParseStringsFile(file);
            Assert.AreEqual("One", strings["LOCOne"]);
            Assert.IsFalse(strings.ContainsKey("LOCEmpty"), "empty (untranslated) entries fall back to English");
        }

        [Test]
        public void SourceStringsLoadTest()
        {
            Localization.LoadSourceStrings(Path.Combine(global::Playnite.PlaynitePaths.LocalizationsPath, global::Playnite.PlaynitePaths.EngLocSourceFileName));
            Assert.AreEqual("Filters", Localization.GetString("LOCFilters"));
            Assert.IsNull(Localization.GetString("LOCDoesNotExist"));
        }
    }
}
