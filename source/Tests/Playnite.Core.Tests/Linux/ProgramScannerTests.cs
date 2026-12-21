using NUnit.Framework;
using Playnite.Common;
using Playnite.Linux;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Playnite.Tests.Linux
{
    /// <summary>Add Game › Scan Automatically… sources: program files in a folder, desktop entries, Flatpak apps.</summary>
    [TestFixture]
    public class ProgramScannerTests
    {
        private static void Executable(string path, byte[] content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, content);
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        [Test]
        public void ScanFolderFindsProgramsAndSkipsUpstreamExclusions()
        {
            using var temp = TempDirectory.Create();
            var root = temp.TempPath;
            var elf = new byte[] { 0x7F, (byte)'E', (byte)'L', (byte)'F', 2, 1, 1 };
            Executable(Path.Combine(root, "Cool_Game", "cool_game.x86_64"), elf);
            Executable(Path.Combine(root, "Cool_Game", "start-game.sh"), new byte[] { (byte)'#', (byte)'!' });
            Executable(Path.Combine(root, "Other", "Other-Game.AppImage"), elf);
            File.WriteAllBytes(Path.Combine(root, "Other", "Game.exe"), new byte[] { (byte)'M', (byte)'Z' });
            File.WriteAllBytes(Path.Combine(root, "Other", "unins000.exe"), new byte[] { (byte)'M', (byte)'Z' });
            File.WriteAllBytes(Path.Combine(root, "Other", "UnityCrashHandler64.exe"), new byte[] { (byte)'M', (byte)'Z' });
            Executable(Path.Combine(root, "Other", "libsteam_api.so"), elf);
            File.WriteAllBytes(Path.Combine(root, "Other", "readme.sh"), new byte[] { (byte)'#' }); // not executable
            File.WriteAllBytes(Path.Combine(root, "Other", "data.bin"), elf); // not executable

            var found = ProgramScanner.ScanFolder(root);
            CollectionAssert.AreEquivalent(new[] { "cool game", "Game", "Other Game", "start game" }, found.Select(a => a.Name));
            var game = found.Single(a => a.Name == "cool game");
            Assert.AreEqual(Path.Combine(root, "Cool_Game"), game.WorkDir);
            Assert.AreEqual(ProgramKind.File, game.Kind);
        }

        [Test]
        public void ExecLinesSplitLikeTheDesktopEntrySpecification()
        {
            CollectionAssert.AreEqual(new[] { "/usr/bin/game", "--level", "two words" }, ProgramScanner.SplitExec("/usr/bin/game --level \"two words\" %U"));
            CollectionAssert.AreEqual(new[] { "/opt/My Game/run", "50%", "a\"b" }, ProgramScanner.SplitExec("\"/opt/My Game/run\" 50%% \"a\\\\\"b\""));
            CollectionAssert.AreEqual(new[] { "flatpak", "run", "--command=x", "org.example.Game" },
                ProgramScanner.SplitExec("flatpak run --command=x org.example.Game %u"));
            CollectionAssert.AreEqual(new[] { "prog", "--file=" }, ProgramScanner.SplitExec("prog --file=%f"));
        }

        [Test]
        public void ArgumentsRoundTripThroughProcessStartSplitting()
        {
            var args = new[] { "plain", "two words", "quote\"inside", "trailing\\", "back\\slash", "" };
            var joined = ProgramScanner.JoinArguments(args);
            var info = new System.Diagnostics.ProcessStartInfo("x", joined);
            // .NET splits Arguments with these rules when it starts the process; check the same way.
            CollectionAssert.AreEqual(args, ParseLikeDotNet(info.Arguments));
        }

        /// <summary>The Windows/.NET command line rules .NET applies to ProcessStartInfo.Arguments on Unix.</summary>
        internal static List<string> ParseLikeDotNet(string text)
        {
            var result = new List<string>();
            var i = 0;
            while (i < text.Length)
            {
                while (i < text.Length && char.IsWhiteSpace(text[i]))
                {
                    i++;
                }

                if (i >= text.Length)
                {
                    break;
                }

                var current = new System.Text.StringBuilder();
                var inQuotes = false;
                while (i < text.Length && (inQuotes || !char.IsWhiteSpace(text[i])))
                {
                    if (text[i] == '\\')
                    {
                        var count = 0;
                        while (i < text.Length && text[i] == '\\')
                        {
                            count++;
                            i++;
                        }

                        if (i < text.Length && text[i] == '"')
                        {
                            current.Append('\\', count / 2);
                            if (count % 2 == 1)
                            {
                                current.Append('"');
                                i++;
                            }
                        }
                        else
                        {
                            current.Append('\\', count);
                        }

                        continue;
                    }

                    if (text[i] == '"')
                    {
                        inQuotes = !inQuotes;
                        i++;
                        continue;
                    }

                    current.Append(text[i++]);
                }

                result.Add(current.ToString());
            }

            return result;
        }

        [Test]
        public void DesktopEntriesListVisibleApplicationsWithIconsAndFlatpakIds()
        {
            using var temp = TempDirectory.Create();
            var user = Path.Combine(temp.TempPath, "user");
            var system = Path.Combine(temp.TempPath, "system");
            // Stand-ins for the programs the entries run (entries whose program is missing are skipped).
            var bin = Path.Combine(temp.TempPath, "bin");
            foreach (var name in new[] { "flatpak", "editor", "nested" })
            {
                Executable(Path.Combine(bin, name), new byte[] { (byte)'#', (byte)'!' });
            }

            void Entry(string dir, string id, string body)
            {
                var path = Path.Combine(dir, "applications", id);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, body.Replace("/usr/bin/", bin + "/").Replace("/usr/games/", bin + "/"));
            }

            Entry(system, "org.example.Game.desktop", "[Desktop Entry]\nType=Application\nName=Example Game\nName[de]=Beispiel\nExec=/usr/bin/flatpak run --branch=stable org.example.Game %U\nIcon=org.example.Game\nCategories=Game;ArcadeGame;\nX-Flatpak=org.example.Game\n\n[Desktop Action new]\nName=Other\nExec=/bin/false\n");
            Entry(system, "editor.desktop", "[Desktop Entry]\nType=Application\nName=Text\\sEditor\nExec=/usr/bin/editor %F\nPath=/tmp\nCategories=Utility;\n");
            Entry(system, "hidden.desktop", "[Desktop Entry]\nType=Application\nName=Hidden\nExec=/bin/true\nNoDisplay=true\n");
            Entry(system, "link.desktop", "[Desktop Entry]\nType=Link\nName=Link\nURL=https://example.com\n");
            Entry(system, "games/nested.desktop", "[Desktop Entry]\nType=Application\nName=Nested Game\nExec=/usr/games/nested\nCategories=Game;\n");
            Entry(system, "gone.desktop", "[Desktop Entry]\nType=Application\nName=Gone\nExec=/tmp/.mount_abc123/usr/bin/gone %u\nCategories=Game;\n");
            Entry(system, "trygone.desktop", "[Desktop Entry]\nType=Application\nName=Try Gone\nTryExec=no-such-program-here\nExec=/bin/true\n");
            Entry(system, "steam_app.desktop", "[Desktop Entry]\nType=Application\nName=Steam Game\nExec=steam steam://rungameid/12210\nCategories=Game;\n");
            Entry(system, "lutris_app.desktop", "[Desktop Entry]\nType=Application\nName=Lutris Game\nExec=lutris lutris:rungameid/4\nCategories=Game;\n");
            // The user's own copy of an entry overrides the system one.
            Entry(user, "editor.desktop", "[Desktop Entry]\nType=Application\nName=My Editor\nExec=/usr/bin/editor\n");

            var icon = Path.Combine(system, "icons", "hicolor", "128x128", "apps", "org.example.Game.png");
            Directory.CreateDirectory(Path.GetDirectoryName(icon));
            File.WriteAllBytes(icon, new byte[] { 1 });

            var apps = ProgramScanner.ReadApplications(new[] { user, system });
            CollectionAssert.AreEqual(new[] { "Example Game", "My Editor", "Nested Game" }, apps.Select(a => a.Name));
            var flatpak = apps[0];
            Assert.AreEqual(ProgramKind.Flatpak, flatpak.Kind);
            Assert.AreEqual("org.example.Game", flatpak.AppId);
            Assert.AreEqual(Path.Combine(bin, "flatpak"), flatpak.Path);
            Assert.AreEqual("run --branch=stable org.example.Game", flatpak.Arguments);
            Assert.AreEqual(icon, flatpak.IconPath);
            Assert.IsTrue(flatpak.IsGame);
            Assert.AreEqual("Flatpak: org.example.Game", flatpak.DisplayPath);
            Assert.AreEqual(ProgramKind.Application, apps[1].Kind);
            Assert.IsFalse(apps[1].IsGame);
            Assert.IsNull(apps[1].Arguments);
        }

        [Test]
        public void DataDirsFollowXdgOrderAndIncludeFlatpakExports()
        {
            var dirs = ProgramScanner.DataDirs("/home/u", "", "/usr/share/:/opt/share");
            CollectionAssert.AreEqual(new[] { "/home/u/.local/share", "/usr/share", "/opt/share", "/home/u/.local/share/flatpak/exports/share", "/var/lib/flatpak/exports/share" }, dirs);
        }
    }
}
