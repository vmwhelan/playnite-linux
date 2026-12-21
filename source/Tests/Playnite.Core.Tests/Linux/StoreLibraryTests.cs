using Microsoft.Data.Sqlite;
using NUnit.Framework;
using Playnite.Common;
using Playnite.Libraries;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System.IO;
using System.Linq;

namespace Playnite.Tests.Linux
{
    [TestFixture]
    public class StoreLibraryTests
    {
        private static void Sql(string db, string sql)
        {
            using var connection = new SqliteConnection($"Data Source={db};Pooling=False");
            connection.Open();
            var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        [Test]
        public void LutrisListsStoreGamesOwnedAndInstalled()
        {
            using var temp = TempDirectory.Create();
            var db = Path.Combine(temp.TempPath, "pga.db");
            Sql(db, @"
CREATE TABLE games (id INTEGER PRIMARY KEY, name TEXT, slug TEXT, platform TEXT, runner TEXT, directory TEXT, lastplayed INTEGER,
  installed INTEGER, configpath TEXT, playtime REAL, service TEXT, service_id TEXT);
CREATE TABLE service_games (id INTEGER PRIMARY KEY, service TEXT, appid TEXT, name TEXT, slug TEXT, icon TEXT, logo TEXT, url TEXT,
  details TEXT, lutris_slug TEXT);
INSERT INTO games (id, name, slug, platform, runner, installed, service, service_id) VALUES
  (7, 'Gwent', 'gwent', 'Windows', 'wine', 1, 'gog', '1971477531'),
  (8, 'My Native Game', 'native', 'Linux', 'linux', 1, NULL, NULL);
INSERT INTO service_games (service, appid, name, slug, lutris_slug) VALUES
  ('gog', '1971477531', 'Gwent', 'gwent', 'gwent'),
  ('gog', '1207658924', 'Unreal Tournament GOTY', 'unreal-tournament', 'unreal-tournament-goty'),
  ('ea_app', 'OFB-EAST:109552677', 'Mass Effect', 'mass-effect', 'mass-effect'),
  ('ubisoft', '4', 'Far Cry 3', 'far-cry-3', NULL),
  ('egs', 'Fortnite', 'Fortnite', 'fortnite', 'fortnite'),
  ('steam', '620', 'Portal 2', 'portal-2', 'portal-2');");

            var lutris = new LutrisLibrary(temp.TempPath);
            var games = lutris.GetGames(new LibraryGetGamesArgs()).ToDictionary(a => a.GameId);
            CollectionAssert.AreEquivalent(new[] { "gog:1971477531", "8", "gog:1207658924", "ea_app:OFB-EAST:109552677", "ubisoft:4", "egs:Fortnite" }, games.Keys);
            Assert.IsTrue(games["gog:1971477531"].IsInstalled, "installed store game keeps its store id");
            Assert.AreEqual("GOG", ((MetadataNameProperty)games["gog:1971477531"].Source).Name);
            Assert.AreEqual("Lutris", ((MetadataNameProperty)games["8"].Source).Name);
            Assert.IsFalse(games["ea_app:OFB-EAST:109552677"].IsInstalled);
            Assert.AreEqual("EA app", ((MetadataNameProperty)games["ea_app:OFB-EAST:109552677"].Source).Name);
            Assert.AreEqual("Ubisoft Connect", ((MetadataNameProperty)games["ubisoft:4"].Source).Name);

            // Starting a store game uses Lutris's own id.
            var gwent = new Game("Gwent") { GameId = "gog:1971477531", PluginId = LutrisLibrary.PluginId, IsInstalled = true };
            Assert.AreEqual("lutris:rungameid/7", lutris.GetPlayController(gwent).Arguments);
            Assert.IsTrue(lutris.IsGameInstalled(gwent));

            var unreal = new Game("Unreal") { GameId = "gog:1207658924", PluginId = LutrisLibrary.PluginId };
            Assert.IsTrue(lutris.CanInstall(unreal));
            Assert.IsFalse(lutris.IsGameInstalled(unreal));
            Assert.IsFalse(lutris.CanInstall(new Game("Native") { GameId = "8" }), "plain Lutris games have nothing to install from");

            // Epic is skipped when Heroic lists it.
            lutris = new LutrisLibrary(temp.TempPath) { SkipOwnedServices = () => new[] { "egs" } };
            Assert.IsFalse(lutris.GetGames(new LibraryGetGamesArgs()).Any(a => a.GameId == "egs:Fortnite"));
        }

        private static string CreateFakeHeroic(string dir)
        {
            var installDir = Path.Combine(dir, "Games", "Hades");
            Directory.CreateDirectory(installDir);
            Directory.CreateDirectory(Path.Combine(dir, "store_cache"));
            Directory.CreateDirectory(Path.Combine(dir, "legendaryConfig", "legendary"));
            Directory.CreateDirectory(Path.Combine(dir, "gog_store"));
            Directory.CreateDirectory(Path.Combine(dir, "nile_config", "nile"));
            Directory.CreateDirectory(Path.Combine(dir, "sideload_apps"));
            File.WriteAllText(Path.Combine(dir, "store_cache", "legendary_library.json"), @"{""library"": [
  {""app_name"": ""Min"", ""title"": ""Hades"", ""developer"": ""Supergiant Games"", ""runner"": ""legendary"", ""is_installed"": true},
  {""app_name"": ""Fortnite"", ""title"": ""Fortnite"", ""runner"": ""legendary""},
  {""app_name"": ""HadesSoundtrack"", ""title"": ""Hades Soundtrack"", ""install"": {""is_dlc"": true}}]}");
            File.WriteAllText(Path.Combine(dir, "legendaryConfig", "legendary", "installed.json"),
                $@"{{""Min"": {{""app_name"": ""Min"", ""title"": ""Hades"", ""install_path"": ""{installDir}"", ""platform"": ""Windows"", ""is_dlc"": false}}}}");
            File.WriteAllText(Path.Combine(dir, "store_cache", "gog_library.json"), @"{""games"": [
  {""app_name"": ""1207658924"", ""title"": ""Unreal Tournament GOTY"", ""runner"": ""gog""},
  {""app_name"": ""1971477531"", ""title"": ""Gwent"", ""runner"": ""gog""}], ""totalGames"": 2}");
            File.WriteAllText(Path.Combine(dir, "gog_store", "installed.json"),
                @"{""installed"": [{""appName"": ""1971477531"", ""install_path"": ""/games/Gwent"", ""platform"": ""linux"", ""is_dlc"": false}]}");
            File.WriteAllText(Path.Combine(dir, "store_cache", "nile_library.json"),
                @"{""library"": [{""app_name"": ""amzn1.adg.product.abc"", ""title"": ""Quake"", ""runner"": ""nile""}]}");
            File.WriteAllText(Path.Combine(dir, "nile_config", "nile", "installed.json"), @"[]");
            File.WriteAllText(Path.Combine(dir, "sideload_apps", "library.json"),
                @"{""games"": [{""app_name"": ""xyz"", ""title"": ""My Sideloaded Game"", ""runner"": ""sideload"", ""is_installed"": true, ""folder_name"": ""/games/side""}]}");
            return dir;
        }

        [Test]
        public void HeroicListsEachStore()
        {
            using var temp = TempDirectory.Create();
            var dir = CreateFakeHeroic(temp.TempPath);

            var epic = new HeroicLibrary(HeroicStore.Epic, dir);
            Assert.AreEqual(HeroicLibrary.EpicId, epic.Id);
            var epicGames = epic.GetGames(new LibraryGetGamesArgs()).ToDictionary(a => a.GameId);
            CollectionAssert.AreEquivalent(new[] { "Min", "Fortnite" }, epicGames.Keys, "DLC is skipped");
            Assert.IsTrue(epicGames["Min"].IsInstalled);
            Assert.AreEqual("pc_windows", ((MetadataSpecProperty)epicGames["Min"].Platforms.Single()).Id);
            Assert.AreEqual("Epic", ((MetadataNameProperty)epicGames["Min"].Source).Name);
            Assert.AreEqual("Supergiant Games", ((MetadataNameProperty)epicGames["Min"].Developers.Single()).Name);
            Assert.IsFalse(epicGames["Fortnite"].IsInstalled);

            var hades = new Game("Hades") { GameId = "Min", PluginId = epic.Id, InstallDirectory = epicGames["Min"].InstallDirectory, IsInstalled = true };
            var controller = epic.GetPlayController(hades);
            Assert.AreEqual("heroic://launch?appName=Min&runner=legendary", controller.Path);
            Assert.AreEqual(TrackingMode.Directory, controller.TrackingMode);
            Assert.IsTrue(epic.IsGameInstalled(hades));

            var gog = new HeroicLibrary(HeroicStore.Gog, dir).GetGames(new LibraryGetGamesArgs()).ToDictionary(a => a.GameId);
            Assert.IsTrue(gog["1971477531"].IsInstalled);
            Assert.AreEqual("/games/Gwent", gog["1971477531"].InstallDirectory);
            Assert.AreEqual("pc_linux", ((MetadataSpecProperty)gog["1971477531"].Platforms.Single()).Id);
            Assert.IsFalse(gog["1207658924"].IsInstalled);

            var amazon = new HeroicLibrary(HeroicStore.Amazon, dir).GetGames(new LibraryGetGamesArgs()).Single();
            Assert.AreEqual("amzn1.adg.product.abc", amazon.GameId);
            Assert.IsFalse(amazon.IsInstalled);

            var side = new HeroicLibrary(HeroicStore.Sideload, dir).GetGames(new LibraryGetGamesArgs()).Single();
            Assert.IsTrue(side.IsInstalled);
            Assert.AreEqual("Heroic", ((MetadataNameProperty)side.Source).Name);

            Assert.IsFalse(new HeroicLibrary(HeroicStore.Epic, Path.Combine(temp.TempPath, "none")).IsAvailable);
        }

        [Test]
        public void ItchListsInstalledAndOwnedGames()
        {
            using var temp = TempDirectory.Create();
            var db = Path.Combine(temp.TempPath, "butler.db");
            Sql(db, @"
CREATE TABLE games (id INTEGER PRIMARY KEY, url TEXT, title TEXT, classification TEXT, cover_url TEXT);
CREATE TABLE caves (id TEXT PRIMARY KEY, game_id INTEGER, install_folder_name TEXT, install_location_id TEXT, seconds_run INTEGER, last_touched_at DATETIME);
CREATE TABLE install_locations (id TEXT PRIMARY KEY, path TEXT);
CREATE TABLE download_keys (id INTEGER PRIMARY KEY, game_id INTEGER, owner_id INTEGER);
INSERT INTO games VALUES (1, 'https://a.itch.io/one', 'Game One', 'game', NULL), (2, 'https://b.itch.io/two', 'Game Two', 'game', NULL),
  (3, 'https://c.itch.io/ost', 'A Soundtrack', 'soundtrack', NULL), (4, 'https://d.itch.io/free', 'Not Mine', 'game', NULL);
INSERT INTO install_locations VALUES ('loc', '/home/u/.config/itch/apps');
INSERT INTO caves VALUES ('cave-1', 1, 'game-one', 'loc', 3600, '2026-01-02T03:04:05Z');
INSERT INTO download_keys VALUES (10, 2, 99), (11, 3, 99);");

            var itch = new ItchLibrary(db);
            var games = itch.GetGames(new LibraryGetGamesArgs()).ToDictionary(a => a.GameId);
            CollectionAssert.AreEquivalent(new[] { "1", "2" }, games.Keys, "owned games only, no soundtracks");
            Assert.IsTrue(games["1"].IsInstalled);
            Assert.AreEqual("/home/u/.config/itch/apps/game-one", games["1"].InstallDirectory);
            Assert.AreEqual(3600UL, games["1"].Playtime);
            Assert.IsFalse(games["2"].IsInstalled);

            var one = new Game("Game One") { GameId = "1", PluginId = ItchLibrary.PluginId, IsInstalled = true };
            Assert.AreEqual("itch://caves/cave-1/launch", itch.GetPlayController(one).Path);
            Assert.IsTrue(itch.IsGameInstalled(one));
            Assert.IsFalse(itch.IsGameInstalled(new Game("Game Two") { GameId = "2" }));
        }
    }
}
