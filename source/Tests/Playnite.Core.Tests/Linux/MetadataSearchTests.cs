using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Playnite.Common;
using Playnite.Database;
using Playnite.Metadata;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;

namespace Playnite.Tests.Linux
{
    /// <summary>The editor's "Download Metadata…" › source › "Select Item" flow, and the Name/Platform/Region/Install Size fields.</summary>
    [TestFixture]
    public class MetadataSearchTests
    {
        private static IgdbMetadata Igdb(List<string> bodies, Func<string, string> answer) => new IgdbMetadata(() => "id", () => "secret")
        {
            RequestSpacing = TimeSpan.Zero,
            Post = (url, body, headers) =>
            {
                if (url.StartsWith("https://id.twitch.tv"))
                {
                    return @"{""access_token"":""tok"",""expires_in"":5000}";
                }

                bodies.Add(body);
                return answer(body);
            }
        };

        [Test]
        public void IgdbSearchListsNameYearPlatformsAndDevelopers()
        {
            var bodies = new List<string>();
            var igdb = Igdb(bodies, body => body.StartsWith("search")
                ? @"[{""id"":1234,""name"":""Grand Theft Auto IV"",""first_release_date"":1209427200,
                     ""platforms"":[{""name"":""PC (Microsoft Windows)""},{""name"":""PlayStation 3""}],
                     ""involved_companies"":[{""company"":{""name"":""Rockstar North""},""developer"":true},{""company"":{""name"":""Rockstar Games""},""developer"":false}]},
                    {""id"":99,""name"":""Grand Theft Auto IV: The Complete Edition""}]"
                : @"[{""id"":1234,""name"":""Grand Theft Auto IV"",""summary"":""Liberty City."",
                     ""platforms"":[{""id"":6,""name"":""PC (Microsoft Windows)""},{""id"":9,""name"":""PlayStation 3""},{""id"":99999,""name"":""Odd Box""}],
                     ""release_dates"":[{""release_region"":2},{""region"":1},{""release_region"":2}]}]");

            var results = igdb.Search("GTA \"IV\"", CancellationToken.None);
            Assert.AreEqual(2, results.Count);
            Assert.AreEqual("Grand Theft Auto IV (2008)", results[0].Title);
            Assert.AreEqual("PC (Microsoft Windows), PlayStation 3 - Rockstar North", results[0].Details);
            Assert.AreEqual("Grand Theft Auto IV: The Complete Edition", results[1].Title, "no year, no details");
            Assert.AreEqual(string.Empty, results[1].Details);
            StringAssert.StartsWith("search \"GTA  IV \";", bodies[0], "quotes in the query can't break the request");

            var data = igdb.FetchResult(results[0], CancellationToken.None);
            StringAssert.Contains("where id = 1234;", bodies[1]);
            Assert.AreEqual("Grand Theft Auto IV", data.Name);
            Assert.AreEqual("Liberty City.", data.Description);
            CollectionAssert.AreEqual(new[] { "pc_windows", "sony_playstation3" }, data.Platforms.OfType<MetadataSpecProperty>().Select(a => a.Id),
                "IGDB platforms become Playnite's platform ids");
            CollectionAssert.AreEqual(new[] { "Odd Box" }, data.Platforms.OfType<MetadataNameProperty>().Select(a => a.Name), "unknown ones keep their name");
            CollectionAssert.AreEqual(new[] { "usa", "europe" }, data.Regions.OfType<MetadataSpecProperty>().Select(a => a.Id), "once each");
            Assert.IsEmpty(igdb.Search("  ", CancellationToken.None));
            Assert.IsNull(igdb.FetchResult(new MetadataSearchResult { Id = "x; fields *" }, CancellationToken.None), "ids must be numbers");
        }

        [Test]
        public void IgdbFindMatchIdIsTheAutomaticMatch()
        {
            var igdb = Igdb(new List<string>(), body => @"[{""id"":5,""name"":""Portal 2""},{""id"":7,""name"":""Portal""}]");
            Assert.AreEqual("7", igdb.FindMatchId(new Game("Portal"), CancellationToken.None));
            Assert.IsNull(igdb.FindMatchId(new Game("Half-Life"), CancellationToken.None));
        }

        [Test]
        public void SteamStoreSearchAndFetchById()
        {
            using var temp = TempDirectory.Create();
            using var db = new GameDatabase(Path.Combine(temp.TempPath, "db"));
            db.OpenDatabase();
            var urls = new List<string>();
            var steam = new SteamStoreMetadata(db)
            {
                GetText = url =>
                {
                    urls.Add(url);
                    return url.Contains("storesearch")
                        ? @"{""items"":[{""type"":""app"",""id"":400,""name"":""Portal"",""platforms"":{""windows"":true,""mac"":true,""linux"":true}},
                                        {""type"":""bundle"",""id"":1,""name"":""Portal Bundle""}]}"
                        : @"{""400"":{""success"":true,""data"":{""name"":""Portal"",""short_description"":""Think with portals."",
                              ""platforms"":{""windows"":true,""mac"":false,""linux"":true}}}}";
                }
            };

            var results = steam.Search("portal & co", CancellationToken.None);
            StringAssert.Contains("term=portal%20%26%20co", urls[0]);
            Assert.AreEqual(1, results.Count, "apps only");
            Assert.AreEqual("Portal", results[0].Title);
            Assert.AreEqual("Windows, macOS, Linux", results[0].Details);

            var data = steam.FetchResult(results[0], CancellationToken.None);
            StringAssert.Contains("appids=400", urls[1]);
            Assert.AreEqual("Portal", data.Name);
            CollectionAssert.AreEqual(new[] { "pc_windows", "pc_linux" }, data.Platforms.OfType<MetadataSpecProperty>().Select(a => a.Id));
            Assert.IsNull(steam.FetchResult(new MetadataSearchResult { Id = "../x" }, CancellationToken.None));
        }

        [Test]
        public void LaunchBoxSearchFindsPartialNamesAndAlternateNames()
        {
            using var temp = TempDirectory.Create();
            var zip = Path.Combine(temp.TempPath, "Metadata.zip");
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(archive.CreateEntry("Metadata.xml").Open()))
            {
                writer.Write(MetadataSourcesTests.LaunchBoxXml);
            }

            var box = new LaunchBoxMetadata(Path.Combine(temp.TempPath, "metadata.db"));
            box.BuildDatabase(zip);

            var results = box.Search("mario world", CancellationToken.None);
            Assert.AreEqual(2, results.Count);
            Assert.AreEqual("Super Mario World (1990)", results[0].Title, "rated entries first");
            Assert.AreEqual("Super Nintendo Entertainment System - Nintendo EAD", results[0].Details);
            Assert.AreEqual("Nintendo Game Boy Advance", results[1].Details);
            Assert.AreEqual("10", box.Search("Super Mario Bros 4", CancellationToken.None).Single().Id, "alternate names");
            Assert.IsEmpty(box.Search("zelda", CancellationToken.None));
            Assert.IsEmpty(box.Search("%", CancellationToken.None), "punctuation alone searches nothing");

            var data = box.FetchResult(results[1], CancellationToken.None);
            Assert.AreEqual("The GBA port.", data.Description);
            Assert.AreEqual("Super Mario World", data.Name);
            Assert.AreEqual("nintendo_gameboyadvance", ((MetadataSpecProperty)data.Platforms.Single()).Id);
            Assert.AreEqual("10", box.FindMatchId(new Game("Super Mario World"), CancellationToken.None), "no platform: the best rated");
        }

        private sealed class OneSource : IMetadataSource
        {
            public string Id => "one";
            public string Name => "One";
            public bool IsReady => true;
            public FetchedMetadata Data { get; set; }
            public FetchedMetadata Fetch(Game game, CancellationToken cancelToken) => Data;
        }

        [Test]
        public void BatchFillsPlatformsRegionsAndInstallSizeButKeepsNames()
        {
            using var temp = TempDirectory.Create();
            using var db = new GameDatabase(Path.Combine(temp.TempPath, "db"));
            db.OpenDatabase();
            var folder = Path.Combine(temp.TempPath, "game");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "data.bin"), new byte[3000]);

            var game = new Game("My Name")
            {
                IsInstalled = true,
                InstallDirectory = folder,
                GameActions = new System.Collections.ObjectModel.ObservableCollection<GameAction>
                {
                    new GameAction { Type = GameActionType.File, Path = "{InstallDir}/game.exe", IsPlayAction = true }
                }
            };
            db.Games.Add(game);
            var source = new OneSource
            {
                Data = new FetchedMetadata
                {
                    Name = "Their Name",
                    Platforms = { new MetadataSpecProperty("pc_windows"), new MetadataNameProperty("Odd Box") },
                    Regions = { new MetadataSpecProperty("europe") }
                }
            };
            var updater = new MetadataUpdater(db, new[] { source }) { GetBytes = _ => null };

            Assert.AreEqual(MetadataResult.Updated, updater.Update(game));
            var saved = db.Games[game.Id];
            Assert.AreEqual("My Name", saved.Name, "a batch download never renames a game");
            Assert.AreEqual("pc_windows", db.Platforms[saved.PlatformIds.Single()].SpecificationId,
                "a Windows program gets PC (Windows), with its id, not every platform the source lists");
            Assert.AreEqual("europe", db.Regions[saved.RegionIds.Single()].SpecificationId);
            Assert.AreEqual(3000UL, saved.InstallSize, "measured from the install folder");

            var off = new MetadataUpdater(db, new[] { source }) { GetBytes = _ => null, IsFieldEnabled = f => f != "InstallSize" };
            var other = new Game("Other") { IsInstalled = true, InstallDirectory = folder };
            db.Games.Add(other);
            off.Update(other);
            Assert.IsNull(db.Games[other.Id].InstallSize, "the field toggle is honoured");
        }

        [Test]
        public void PlatformsComeFromWhatTheGameRunsNotEveryRelease()
        {
            using var temp = TempDirectory.Create();
            using var db = new GameDatabase(Path.Combine(temp.TempPath, "db"));
            db.OpenDatabase();
            var gb = db.Platforms.Add(new MetadataSpecProperty("nintendo_gameboy"));
            var gbc = db.Platforms.Add(new MetadataSpecProperty("nintendo_gameboycolor"));
            var emulator = new Emulator("Gambatte")
            {
                CustomProfiles = new System.Collections.ObjectModel.ObservableCollection<CustomEmulatorProfile>
                {
                    new CustomEmulatorProfile { Name = "Default", Platforms = new List<Guid> { gb.Id, gbc.Id } }
                }
            };
            db.Emulators.Add(emulator);
            List<string> Pick(Guid pluginId, GameAction action, params string[] found) => MetadataIds.ChoosePlatforms(
                found.Select(a => (MetadataProperty)new MetadataSpecProperty(a)).ToList(),
                MetadataIds.HintFor(pluginId, action == null ? null : new[] { action }, db)).Select(a => ((MetadataSpecProperty)a).Id).ToList();

            var gta = new[] { "sony_playstation3", "nintendo_64", "pc_windows", "pc_dos", "sony_playstation" };
            var steam = Guid.NewGuid();
            CollectionAssert.AreEqual(new[] { "pc_windows" }, Pick(steam, null, gta), "a library game is the PC version");
            CollectionAssert.AreEqual(new[] { "pc_linux" }, Pick(Guid.Empty, new GameAction { Type = GameActionType.File, Path = "/opt/game/run" }, "pc_windows", "pc_linux", "macintosh"),
                "a native program is the Linux version");
            CollectionAssert.AreEqual(new[] { "pc_linux" }, Pick(Guid.Empty, new GameAction { Type = GameActionType.File, Path = "/opt/game/run" }, "pc_windows", "macintosh"),
                "a native program stays Linux even when the source doesn't list it");
            CollectionAssert.IsEmpty(Pick(steam, null, "sony_playstation3", "xbox360"), "a PC game matched to console releases gets nothing");

            var emulated = new GameAction { Type = GameActionType.Emulator, EmulatorId = emulator.Id, EmulatorProfileId = emulator.CustomProfiles[0].Id };
            CollectionAssert.AreEqual(new[] { "nintendo_gameboy" }, Pick(Guid.Empty, emulated, "nintendo_gameboy", "nintendo_3ds", "pc_windows"),
                "an emulated game gets the platform its emulator runs");
            CollectionAssert.IsEmpty(Pick(Guid.Empty, emulated, "pc_windows", "sony_playstation"));

            CollectionAssert.AreEqual(new[] { "nintendo_64" }, Pick(Guid.Empty, null, "nintendo_64"), "a blank game takes a single platform");
            CollectionAssert.IsEmpty(Pick(Guid.Empty, null, gta), "but can't choose between several");

            // Regions: several are the game's release regions, so only a single one is filled.
            var game = new Game("Region Test") { PluginId = steam };
            db.Games.Add(game);
            var updater = new MetadataUpdater(db, new[] { new OneSource { Data = new FetchedMetadata
            {
                Platforms = gta.Select(a => (MetadataProperty)new MetadataSpecProperty(a)).ToList(),
                Regions = { new MetadataSpecProperty("usa"), new MetadataSpecProperty("europe") }
            } } }) { GetBytes = _ => null };
            updater.Update(game);
            var saved = db.Games[game.Id];
            Assert.AreEqual("pc_windows", db.Platforms[saved.PlatformIds.Single()].SpecificationId);
            Assert.IsFalse(saved.RegionIds.HasItems());
        }

        [Test]
        public void MetadataIdsNameValues()
        {
            Assert.AreEqual("PC (Windows)", MetadataIds.NameOf(new MetadataSpecProperty("pc_windows")));
            Assert.AreEqual("Europe", MetadataIds.NameOf(new MetadataSpecProperty("europe"), region: true));
            Assert.AreEqual("Odd", MetadataIds.NameOf(new MetadataNameProperty("Odd")));
            Assert.IsInstanceOf<MetadataNameProperty>(MetadataIds.PlatformFromIgdb(123456, "Unknown"));
            Assert.IsNull(MetadataIds.RegionFromIgdb(123456));
        }
    }
}
