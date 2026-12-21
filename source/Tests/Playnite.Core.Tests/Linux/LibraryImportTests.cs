using Microsoft.Data.Sqlite;
using NUnit.Framework;
using Playnite.Common;
using Playnite.Database;
using Playnite.Libraries;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.IO;
using System.Linq;

namespace Playnite.Tests.Linux
{
    [TestFixture]
    public class VdfTests
    {
        [Test]
        public void ParsesNestedQuotedEscapedAndComments()
        {
            var vdf = VdfNode.Parse(@"
// comment
""Root""
{
    ""Name""    ""Some \""quoted\"" text""
    ""Child""
    {
        ""Value"" ""42""
        unquoted  token
    }
    ""Name"" ""later wins""
}");
            Assert.AreEqual("later wins", vdf.Get("root", "NAME").Value);
            Assert.AreEqual(42, vdf.Get("Root", "Child").GetLong("value"));
            Assert.AreEqual("token", vdf.Get("Root", "Child", "unquoted").Value);
            Assert.IsNull(vdf.Get("Root", "Missing", "Deeper"));
            Assert.Throws<FormatException>(() => VdfNode.Parse(@"""a"" { ""b"" ""c"""));
        }

        /// <summary>Writes a shortcuts.vdf like Steam's: 0x00 map, 0x01 string, 0x02 int32, 0x08 end.</summary>
        public static byte[] BuildShortcuts(params (uint appId, string name, string exe, string startDir, bool hidden)[] entries)
        {
            var bytes = new System.Collections.Generic.List<byte>();
            void str(string s) { bytes.AddRange(System.Text.Encoding.UTF8.GetBytes(s)); bytes.Add(0); }
            bytes.Add(0); str("shortcuts");
            for (var i = 0; i < entries.Length; i++)
            {
                var e = entries[i];
                bytes.Add(0); str(i.ToString());
                bytes.Add(2); str("appid"); bytes.AddRange(BitConverter.GetBytes(e.appId));
                bytes.Add(1); str("AppName"); str(e.name);
                bytes.Add(1); str("Exe"); str($"\"{e.exe}\"");
                bytes.Add(1); str("StartDir"); str($"\"{e.startDir}\"");
                bytes.Add(2); str("IsHidden"); bytes.AddRange(BitConverter.GetBytes(e.hidden ? 1 : 0));
                bytes.Add(0); str("tags"); bytes.Add(8);
                bytes.Add(8);
            }

            bytes.Add(8);
            bytes.Add(8);
            return bytes.ToArray();
        }

        [Test]
        public void ParsesBinaryVdf()
        {
            var vdf = VdfNode.ParseBinary(BuildShortcuts((3813746790, "Game", "/g/game.exe", "/g", false)));
            var entry = vdf.Get("shortcuts", "0");
            Assert.AreEqual("3813746790", entry.GetString("appid")); // unsigned, though stored as int32
            Assert.AreEqual("Game", entry.GetString("appname"));
            Assert.AreEqual("\"/g/game.exe\"", entry.GetString("Exe"));
            Assert.Throws<FormatException>(() => VdfNode.ParseBinary(new byte[] { 0, (byte)'a', 0, 1, (byte)'b' }));
        }
    }

    [TestFixture]
    public class SteamLibraryTests
    {
        private static void WriteManifest(string steamapps, string appId, string name, string dir, int flags = 4)
        {
            Directory.CreateDirectory(Path.Combine(steamapps, "common", dir));
            File.WriteAllText(Path.Combine(steamapps, $"appmanifest_{appId}.acf"), $@"""AppState""
{{
	""appid""		""{appId}""
	""name""		""{name}""
	""StateFlags""		""{flags}""
	""installdir""		""{dir}""
	""SizeOnDisk""		""1000""
}}");
        }

        public static string CreateFakeSteam(string root, string secondLibrary)
        {
            var main = Path.Combine(root, "steamapps");
            var second = Path.Combine(secondLibrary, "steamapps");
            Directory.CreateDirectory(main);
            Directory.CreateDirectory(second);
            File.WriteAllText(Path.Combine(main, "libraryfolders.vdf"), $@"""libraryfolders""
{{
	""0"" {{ ""path"" ""{root}"" ""apps"" {{ ""10"" ""1"" }} }}
	""1"" {{ ""path"" ""{secondLibrary}"" }}
	""2"" {{ ""path"" ""/nonexistent/library"" }}
}}");
            WriteManifest(main, "10", "Native Game", "NativeGame");
            File.Copy("/bin/true", Path.Combine(main, "common", "NativeGame", "game.x86_64")); // a real ELF binary
            WriteManifest(main, "1493710", "Proton Experimental", "Proton - Experimental");
            WriteManifest(second, "20", "Windows Game", "WinGame");
            WriteManifest(second, "30", "Half Downloaded", "Half", flags: 1026);
            Directory.CreateDirectory(Path.Combine(second, "compatdata", "20"));

            var cache = Path.Combine(root, "appcache", "librarycache");
            Directory.CreateDirectory(Path.Combine(cache, "10", "abc123"));
            File.WriteAllBytes(Path.Combine(cache, "10", "abc123", "library_600x900.jpg"), new byte[] { 1 });
            File.WriteAllBytes(Path.Combine(cache, "20_library_600x900.jpg"), new byte[] { 2 });
            Directory.CreateDirectory(Path.Combine(cache, "40", "def"));
            WriteManifest(main, "40", "Capsule Game", "Capsule");
            File.WriteAllBytes(Path.Combine(cache, "40", "def", "library_capsule.jpg"), new byte[] { 4 });

            var config = Path.Combine(root, "userdata", "123", "config");
            Directory.CreateDirectory(config);
            File.WriteAllText(Path.Combine(config, "localconfig.vdf"), @"""UserLocalConfigStore"" { ""Software"" { ""Valve"" { ""Steam"" { ""apps"" {
    ""10"" { ""Playtime"" ""90"" ""LastPlayed"" ""1700000000"" }
} } } } }");
            var shortcutDir = Path.Combine(Path.GetDirectoryName(root), "Shortcut Game");
            Directory.CreateDirectory(shortcutDir);
            File.WriteAllBytes(Path.Combine(config, "shortcuts.vdf"), VdfTests.BuildShortcuts(
                (3813746790, "Shortcut Game", Path.Combine(shortcutDir, "game.exe"), shortcutDir, false),
                (5, "Hidden One", "/bin/true", "/bin", true)));
            Directory.CreateDirectory(Path.Combine(config, "grid"));
            File.WriteAllBytes(Path.Combine(config, "grid", "3813746790p.png"), new byte[] { 5 });
            return root;
        }

        [Test]
        public void ScansInstalledGamesAcrossLibraries()
        {
            using (var temp = TempDirectory.Create())
            {
                var root = CreateFakeSteam(Path.Combine(temp.TempPath, "Steam"), Path.Combine(temp.TempPath, "Library2"));
                var steam = new SteamLibrary(root);
                Assert.IsTrue(steam.IsAvailable);
                Assert.AreEqual(2, steam.GetLibraryFolders().Count);

                var all = steam.GetGames(new LibraryGetGamesArgs()).ToList();
                // No tools, partial installs or hidden shortcuts.
                CollectionAssert.AreEquivalent(new[] { "10", "20", "40", "16379917738308534272" }, all.Select(a => a.GameId));

                var shortcut = all.Single(a => a.Name == "Shortcut Game");
                Assert.AreEqual("16379917738308534272", shortcut.GameId); // the id Steam uses in steam://rungameid/
                Assert.AreEqual("pc_windows", ((MetadataSpecProperty)shortcut.Platforms.Single()).Id);
                StringAssert.EndsWith("Shortcut Game", shortcut.InstallDirectory);
                StringAssert.EndsWith("3813746790p.png", shortcut.CoverImage.Path);
                StringAssert.EndsWith("def/library_capsule.jpg", all.Single(a => a.GameId == "40").CoverImage.Path);

                var games = all.Where(a => a.GameId == "10" || a.GameId == "20").OrderBy(a => a.GameId).ToList();

                var native = games[0];
                Assert.AreEqual("Native Game", native.Name);
                Assert.AreEqual(Path.Combine(root, "steamapps", "common", "NativeGame"), native.InstallDirectory);
                Assert.AreEqual(90UL * 60, native.Playtime);
                Assert.AreEqual(DateTimeOffset.FromUnixTimeSeconds(1700000000).LocalDateTime, native.LastActivity);
                Assert.AreEqual("pc_linux", ((MetadataSpecProperty)native.Platforms.Single()).Id);
                StringAssert.EndsWith("abc123/library_600x900.jpg", native.CoverImage.Path);

                var windows = games[1];
                Assert.AreEqual("pc_windows", ((MetadataSpecProperty)windows.Platforms.Single()).Id);
                StringAssert.EndsWith("20_library_600x900.jpg", windows.CoverImage.Path);
                Assert.IsNull(windows.BackgroundImage);
            }
        }

        [Test]
        public void DetectsNativeBinaries()
        {
            using (var temp = TempDirectory.Create())
            {
                var dir = Path.Combine(temp.TempPath, "game", "bin");
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "game.exe"), "MZ");
                Assert.IsFalse(SteamLibrary.HasNativeBinary(Path.Combine(temp.TempPath, "game")));
                File.Copy("/bin/true", Path.Combine(dir, "game.x86_64"));
                Assert.IsTrue(SteamLibrary.HasNativeBinary(Path.Combine(temp.TempPath, "game")));
            }
        }

        [Test]
        public void ImportsUpdatesAndMarksUninstalled()
        {
            using (var temp = TempDirectory.Create())
            using (var db = new GameDatabase(Path.Combine(temp.TempPath, "db")))
            {
                db.OpenDatabase();
                var root = CreateFakeSteam(Path.Combine(temp.TempPath, "Steam"), Path.Combine(temp.TempPath, "Library2"));
                var importer = new LibraryImporter(db, new LocalLibraryPlugin[] { new SteamLibrary(root), new LutrisLibrary(Path.Combine(temp.TempPath, "nolutris")) }, () => PlaytimeImportMode.NewImportsOnly);

                var first = importer.ImportAll();
                Assert.AreEqual(4, first.Added);
                CollectionAssert.AreEqual(new[] { "Steam" }, first.Libraries);
                var native = db.Games.Single(a => a.GameId == "10");
                Assert.AreEqual(SteamLibrary.PluginId, native.PluginId);
                Assert.IsTrue(native.IsInstalled);
                Assert.AreEqual("Steam", db.Sources[native.SourceId].Name);
                Assert.AreEqual("PC (Linux)", db.Platforms[native.PlatformIds.Single()].Name);
                Assert.IsTrue(File.Exists(db.GetFullFilePath(native.CoverImage)), "cover copied into the library");

                var controller = importer.GetPlayController(native);
                Assert.AreEqual(AutomaticPlayActionType.Url, controller.Type);
                Assert.AreEqual("steam://rungameid/10", controller.Path);
                Assert.AreEqual(TrackingMode.Directory, controller.TrackingMode);
                Assert.AreEqual(native.InstallDirectory, controller.TrackingPath);

                // Uninstall game 20 in Steam: the next import flags it, adds nothing new.
                File.Delete(Path.Combine(temp.TempPath, "Library2", "steamapps", "appmanifest_20.acf"));
                var second = importer.ImportAll();
                Assert.AreEqual(0, second.Added);
                Assert.AreEqual(1, second.Uninstalled);
                var windows = db.Games.Single(a => a.GameId == "20");
                Assert.IsFalse(windows.IsInstalled);
                Assert.IsNull(importer.GetPlayController(windows));
                Assert.AreEqual(4, db.Games.Count);
            }
        }

        private const string OwnedJson = @"{""response"":{""game_count"":4,""games"":[
            {""appid"":10,""name"":""Native Game"",""playtime_forever"":5},
            {""appid"":500,""name"":""Owned Game "",""playtime_forever"":120,""rtime_last_played"":1700000000},
            {""appid"":1493710,""name"":""Proton Experimental"",""playtime_forever"":0},
            {""appid"":600,""name"":""Never Played"",""playtime_forever"":0,""rtime_last_played"":0}]}}";

        [Test]
        public void ListsOwnedGamesWithApiKey()
        {
            using (var temp = TempDirectory.Create())
            {
                var root = CreateFakeSteam(Path.Combine(temp.TempPath, "Steam"), Path.Combine(temp.TempPath, "Library2"));
                string requested = null;
                var steam = new SteamLibrary(root) { HttpGet = url => { requested = url; return OwnedJson; } };

                // No key: no request at all.
                Assert.AreEqual(4, steam.GetGames(new LibraryGetGamesArgs()).Count());
                Assert.IsNull(requested);

                steam.ApiKey = () => "KEY 1";
                var all = steam.GetGames(new LibraryGetGamesArgs()).ToList();
                StringAssert.Contains("key=KEY%201", requested);
                StringAssert.Contains("steamid=76561197960265851", requested); // userdata/123
                Assert.AreEqual(6, all.Count, "installed games plus owned ones, no tool, no duplicate");
                Assert.IsTrue(all.Single(a => a.GameId == "10").IsInstalled);

                var owned = all.Single(a => a.GameId == "500");
                Assert.IsFalse(owned.IsInstalled);
                Assert.AreEqual("Owned Game", owned.Name);
                Assert.AreEqual(120UL * 60, owned.Playtime);
                Assert.AreEqual("pc_windows", ((MetadataSpecProperty)owned.Platforms.Single()).Id, "owned games are PC games, as upstream");
                Assert.AreEqual(DateTimeOffset.FromUnixTimeSeconds(1700000000).LocalDateTime, owned.LastActivity);
                Assert.IsNull(all.Single(a => a.GameId == "600").LastActivity);
                CollectionAssert.IsEmpty(steam.ScanWarnings);

                // A failing request keeps the installed games and reports a warning.
                steam.HttpGet = _ => throw new UnauthorizedAccessException("Steam rejected the Web API key.");
                Assert.AreEqual(4, steam.GetGames(new LibraryGetGamesArgs()).Count());
                StringAssert.Contains("rejected", steam.ScanWarnings.Single());

                // Private profile: empty response.
                steam.HttpGet = _ => @"{""response"":{}}";
                Assert.AreEqual(4, steam.GetGames(new LibraryGetGamesArgs()).Count());
                StringAssert.Contains("private", steam.ScanWarnings.Single());
            }
        }

        [Test]
        public void InstallsThroughSteamAndNoticesWhenDone()
        {
            using (var temp = TempDirectory.Create())
            using (var db = new GameDatabase(Path.Combine(temp.TempPath, "db")))
            {
                db.OpenDatabase();
                var root = CreateFakeSteam(Path.Combine(temp.TempPath, "Steam"), Path.Combine(temp.TempPath, "Library2"));
                var steam = new SteamLibrary(root) { ApiKey = () => "key", HttpGet = _ => OwnedJson };
                var importer = new LibraryImporter(db, new LocalLibraryPlugin[] { steam }, () => PlaytimeImportMode.Always);
                var result = importer.ImportAll();
                Assert.AreEqual(6, result.Added);

                var owned = db.Games.Single(a => a.GameId == "500");
                Assert.IsFalse(owned.IsInstalled);
                Assert.AreEqual("PC (Windows)", db.Platforms[owned.PlatformIds.Single()].Name, "owned games are PC games, as upstream");
                Assert.IsTrue(importer.CanInstall(owned));
                Assert.IsFalse(importer.CanUninstall(owned));
                Assert.IsNull(importer.GetPlayController(owned));
                Assert.AreEqual(false, steam.IsGameInstalled(owned));

                var shortcut = db.Games.Single(a => a.Name == "Shortcut Game");
                Assert.IsTrue(SteamLibrary.IsShortcutId(shortcut.GameId));
                Assert.IsFalse(importer.CanUninstall(shortcut), "Steam can't uninstall a non-Steam shortcut");
                Assert.IsNull(steam.IsGameInstalled(shortcut));
                Assert.IsTrue(importer.CanUninstall(db.Games.Single(a => a.GameId == "10")));

                // Steam starts downloading: manifest without the installed flag.
                var main = Path.Combine(root, "steamapps");
                WriteManifest(main, "500", "Owned Game", "OwnedGame", flags: 1026);
                Assert.AreEqual(false, steam.IsGameInstalled(owned));
                WriteManifest(main, "500", "Owned Game", "OwnedGame");
                Assert.AreEqual(true, steam.IsGameInstalled(owned));

                importer.ImportLibrary(SteamLibrary.PluginId);
                owned = db.Games[owned.Id];
                Assert.IsTrue(owned.IsInstalled);
                Assert.AreEqual(Path.Combine(main, "common", "OwnedGame"), owned.InstallDirectory);
                Assert.AreEqual("PC (Windows)", db.Platforms[owned.PlatformIds.Single()].Name, "still one platform once installed");
                Assert.IsNotNull(importer.GetPlayController(owned));

                // Uninstalled in Steam again: back to not installed, still in the library.
                File.Delete(Path.Combine(main, "appmanifest_500.acf"));
                Assert.AreEqual(false, steam.IsGameInstalled(owned));
                importer.ImportLibrary(SteamLibrary.PluginId);
                Assert.IsFalse(db.Games[owned.Id].IsInstalled);
            }
        }
    }

    [TestFixture]
    public class LutrisLibraryTests
    {
        private static string CreateFakeLutris(string dir)
        {
            Directory.CreateDirectory(Path.Combine(dir, "coverart"));
            File.WriteAllBytes(Path.Combine(dir, "coverart", "gog-game.jpg"), new byte[] { 1 });
            var gameDir = Path.Combine(dir, "Games", "gog-game");
            Directory.CreateDirectory(gameDir);
            using (var connection = new SqliteConnection($"Data Source={Path.Combine(dir, "pga.db")};Pooling=False"))
            {
                connection.Open();
                var cmd = connection.CreateCommand();
                // Same columns as Lutris 0.5.x (subset used by the importer plus some extras).
                cmd.CommandText = @"
CREATE TABLE games (id INTEGER PRIMARY KEY, name TEXT, sortname TEXT, slug TEXT, installer_slug TEXT, parent_slug TEXT,
  platform TEXT, runner TEXT, executable TEXT, directory TEXT, updated DATETIME, lastplayed INTEGER, installed INTEGER,
  installed_at INTEGER, year INTEGER, configpath TEXT, has_custom_banner INTEGER, has_custom_icon INTEGER,
  has_custom_coverart_big INTEGER, playtime REAL, service TEXT, service_id TEXT, discord_id TEXT);
INSERT INTO games (id, name, slug, platform, runner, directory, lastplayed, installed, playtime) VALUES
  (1, 'GOG Game', 'gog-game', 'Windows', 'wine', $dir, 1700000000, 1, 1.5),
  (2, 'Steam Dup', 'steam-dup', 'Linux', 'steam', NULL, NULL, 1, 0),
  (3, 'Removed', 'removed', 'Linux', 'linux', NULL, NULL, 0, 0),
  (4, 'Snes Thing', 'snes-thing', 'Nintendo SNES', 'libretro', NULL, NULL, 1, NULL);
INSERT INTO games (id, name, slug, platform, runner, installed, configpath) VALUES
  (5, 'Shortcut Via Lutris', 'shortcut', 'Windows', 'linux', 1, 'shortcut-123');";
                cmd.Parameters.AddWithValue("$dir", gameDir);
                cmd.ExecuteNonQuery();
            }

            // A Lutris entry that only opens a Steam shortcut: skipped (Steam imports it).
            Directory.CreateDirectory(Path.Combine(dir, "games"));
            File.WriteAllText(Path.Combine(dir, "games", "shortcut-123.yml"), "game:\n  exe: /usr/bin/steam\n  args: steam://rungameid/16379917738308534272\nsystem: {}\n");
            return dir;
        }

        [Test]
        public void ScansInstalledNonSteamGames()
        {
            using (var temp = TempDirectory.Create())
            {
                var lutris = new LutrisLibrary(CreateFakeLutris(temp.TempPath));
                var games = lutris.GetGames(new LibraryGetGamesArgs()).OrderBy(a => a.GameId).ToList();
                CollectionAssert.AreEqual(new[] { "1", "4" }, games.Select(a => a.GameId));

                var gog = games[0];
                Assert.AreEqual("GOG Game", gog.Name);
                Assert.AreEqual(5400UL, gog.Playtime);
                Assert.AreEqual("pc_windows", ((MetadataSpecProperty)gog.Platforms.Single()).Id);
                Assert.IsNotNull(gog.CoverImage);
                Assert.AreEqual("Nintendo SNES", ((MetadataNameProperty)games[1].Platforms.Single()).Name);
                Assert.IsNull(games[1].CoverImage);

                var controller = lutris.GetPlayController(new Game("GOG Game") { GameId = "1", PluginId = LutrisLibrary.PluginId, InstallDirectory = gog.InstallDirectory, IsInstalled = true });
                Assert.AreEqual("lutris", controller.Path);
                Assert.AreEqual("lutris:rungameid/1", controller.Arguments);
                Assert.AreEqual(TrackingMode.Directory, controller.TrackingMode);

                var noDir = lutris.GetPlayController(new Game("Snes Thing") { GameId = "4", IsInstalled = true });
                Assert.AreEqual(TrackingMode.Process, noDir.TrackingMode);
            }
        }

        [Test]
        public void SteamIconIsTheHashNamedFileNotTheLogo()
        {
            using (var temp = TempDirectory.Create())
            {
                var cache = Path.Combine(temp.TempPath, "appcache", "librarycache");
                Directory.CreateDirectory(Path.Combine(cache, "620"));
                File.WriteAllText(Path.Combine(cache, "620", "logo.png"), "x");
                File.WriteAllText(Path.Combine(cache, "620", "header.jpg"), "x");
                var icon = Path.Combine(cache, "620", "7807d6dcd71d8161465619b4f041794b0353a6d0.jpg");
                File.WriteAllText(icon, "x");
                File.WriteAllText(Path.Combine(cache, "400_icon.jpg"), "x");
                Directory.CreateDirectory(Path.Combine(temp.TempPath, "steamapps"));
                File.WriteAllText(Path.Combine(temp.TempPath, "steamapps", "libraryfolders.vdf"), "\"libraryfolders\" { }");

                var steam = new SteamLibrary(temp.TempPath);
                Assert.AreEqual(icon, steam.FindIcon("620"));
                Assert.AreEqual(Path.Combine(cache, "400_icon.jpg"), steam.FindIcon("400"));
                Assert.IsNull(steam.FindIcon("999"));

                // A wide PNG (a logo) is replaced; a square one is a real icon.
                string Png(string name, int width, int height)
                {
                    var bytes = new byte[24];
                    new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(bytes, 0);
                    BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(width)).CopyTo(bytes, 16);
                    BitConverter.GetBytes(System.Net.IPAddress.HostToNetworkOrder(height)).CopyTo(bytes, 20);
                    var path = Path.Combine(temp.TempPath, name);
                    File.WriteAllBytes(path, bytes);
                    return path;
                }

                Assert.IsTrue(LibraryImporter.IsLogoSized(Png("logo.png", 640, 360)));
                Assert.IsFalse(LibraryImporter.IsLogoSized(Png("icon.png", 256, 256)));
                Assert.IsFalse(LibraryImporter.IsLogoSized(icon));
            }
        }
    }
}
