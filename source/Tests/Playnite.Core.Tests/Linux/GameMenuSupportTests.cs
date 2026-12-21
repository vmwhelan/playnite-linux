using NUnit.Framework;
using Playnite.Common;
using Playnite.Linux;
using Playnite.SDK.Models;
using System;
using System.IO;

namespace Playnite.Tests.Linux
{
    [TestFixture]
    public class GameMenuSupportTests
    {
        [Test]
        public void DesktopShortcutStartsTheGameThroughPlaynite()
        {
            using (var temp = TempDirectory.Create())
            {
                var game = new Game("Rust & Bloom: 100% \"Edition\"") { Id = Guid.Parse("5b9c1c56-3f4e-4d8c-9a8e-0c7c8f0a1b2c") };
                var icon = Path.Combine(temp.TempPath, "icon.png");
                File.WriteAllText(icon, "x");
                var path = DesktopShortcut.Create(game, new[] { "/usr/bin/dotnet", "/opt/my apps/Playnite.UI.dll" }, icon, Path.Combine(temp.TempPath, "Desktop"));

                var entry = File.ReadAllText(path);
                StringAssert.StartsWith("[Desktop Entry]", entry);
                StringAssert.Contains("Name=Rust & Bloom: 100% \"Edition\"", entry);
                StringAssert.Contains("Exec=/usr/bin/dotnet \"/opt/my apps/Playnite.UI.dll\" --start 5b9c1c56-3f4e-4d8c-9a8e-0c7c8f0a1b2c", entry);
                StringAssert.Contains($"Icon={icon}", entry);
                Assert.IsTrue(File.GetUnixFileMode(path).HasFlag(UnixFileMode.UserExecute), "file managers only run executable launchers");

                // A missing icon falls back to the theme's game icon.
                StringAssert.Contains("Icon=applications-games", DesktopShortcut.CreateEntry(game, new[] { "playnite" }, null));
                Assert.AreEqual("\"50%% off \\\\$now\"", DesktopShortcut.QuoteArgument("50% off $now"));
            }
        }

        [Test]
        public void DesktopFolderComesFromUserDirs()
        {
            using (var temp = TempDirectory.Create())
            {
                var home = Path.Combine(temp.TempPath, "home");
                var config = Path.Combine(home, ".config");
                Assert.AreEqual(Path.Combine(home, "Desktop"), DesktopShortcut.GetDesktopFolder(home, config));

                Directory.CreateDirectory(config);
                File.WriteAllText(Path.Combine(config, "user-dirs.dirs"), "# comment\nXDG_DESKTOP_DIR=\"$HOME/Schreibtisch\"\n");
                Assert.AreEqual(Path.Combine(home, "Schreibtisch"), DesktopShortcut.GetDesktopFolder(home, config));
            }
        }

        [Test]
        public void InstallSizeAddsUpFilesWithoutFollowingLinks()
        {
            using (var temp = TempDirectory.Create())
            {
                var game = Path.Combine(temp.TempPath, "game");
                Directory.CreateDirectory(Path.Combine(game, "data"));
                File.WriteAllBytes(Path.Combine(game, "game.bin"), new byte[1000]);
                File.WriteAllBytes(Path.Combine(game, "data", "pak0"), new byte[2500]);
                var elsewhere = Path.Combine(temp.TempPath, "elsewhere");
                Directory.CreateDirectory(elsewhere);
                File.WriteAllBytes(Path.Combine(elsewhere, "big"), new byte[100000]);
                Directory.CreateSymbolicLink(Path.Combine(game, "linked"), elsewhere);

                Assert.AreEqual(3500UL, InstallSize.Calculate(game));
                Assert.IsNull(InstallSize.Calculate(Path.Combine(temp.TempPath, "missing")));
            }
        }

        [Test]
        public void LaunchCommandSetsDotnetRootForAPerUserRuntime()
        {
            const string app = "/home/u/playnite/Playnite.UI";
            CollectionAssert.AreEqual(new[] { "env", "DOTNET_ROOT=/home/u/.dotnet", app },
                DesktopShortcut.CommandFor(app, "/home/u/.dotnet/shared/Microsoft.NETCore.App/10.0.6/System.Private.CoreLib.dll", "/home/u/playnite/"),
                "Sunshine, autostart and desktop entries don't have DOTNET_ROOT");
            CollectionAssert.AreEqual(new[] { app },
                DesktopShortcut.CommandFor(app, "/usr/share/dotnet/shared/Microsoft.NETCore.App/10.0.6/System.Private.CoreLib.dll", "/home/u/playnite/"),
                "a system-wide runtime is found anyway");
            CollectionAssert.AreEqual(new[] { app },
                DesktopShortcut.CommandFor(app, "/home/u/playnite/System.Private.CoreLib.dll", "/home/u/playnite/"),
                "self-contained");
            CollectionAssert.AreEqual(new[] { "/usr/bin/dotnet", "/home/u/playnite/Playnite.UI.dll" },
                DesktopShortcut.CommandFor("/usr/bin/dotnet", "/usr/share/dotnet/shared/Microsoft.NETCore.App/10.0.6/System.Private.CoreLib.dll", "/home/u/playnite/"));
        }
    }
}
