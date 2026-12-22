using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Playnite.Common;
using Playnite.Database;
using Playnite.Libraries;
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
    [TestFixture]
    public class MetadataSourcesTests
    {
        private const string IgdbGame = @"[{""id"":1234,""name"":""Grand Theft Auto IV"",
            ""summary"":""Niko Bellic arrives in Liberty City."",
            ""first_release_date"":1209427200,""aggregated_rating"":97.4,""rating"":86.6,""url"":""https://www.igdb.com/games/grand-theft-auto-iv"",
            ""genres"":[{""id"":5,""name"":""Shooter""},{""id"":10,""name"":""Racing""}],
            ""themes"":[{""id"":1,""name"":""Action""},{""id"":38,""name"":""Open world""}],
            ""game_modes"":[{""id"":1,""name"":""Single player""},{""id"":2,""name"":""Multiplayer""}],
            ""involved_companies"":[
                {""company"":{""name"":""Rockstar North""},""developer"":true,""publisher"":false},
                {""company"":{""name"":""Rockstar Games""},""developer"":false,""publisher"":true}],
            ""cover"":{""image_id"":""co2lbd""},
            ""artworks"":[{""image_id"":""ar5xx""}],
            ""franchises"":[{""name"":""Grand Theft Auto""}],
            ""websites"":[{""url"":""https://en.wikipedia.org/wiki/GTA_IV"",""category"":3},{""url"":""https://www.reddit.com/r/GTAIV"",""type"":14},{""url"":""https://example.com/x"",""category"":99}]}]";

        [Test]
        public void IgdbMapsFieldsLikeUpstream()
        {
            var data = IgdbMetadata.Convert((JObject)JArray.Parse(IgdbGame)[0]);
            Assert.AreEqual("Niko Bellic arrives in Liberty City.", data.Description);
            CollectionAssert.AreEqual(new[] { "Shooter", "Racing" }, data.Genres);
            CollectionAssert.AreEqual(new[] { "Action", "Open world" }, data.Tags);
            CollectionAssert.AreEqual(new[] { "Single Player", "Multiplayer" }, data.Features);
            CollectionAssert.AreEqual(new[] { "Rockstar North" }, data.Developers);
            CollectionAssert.AreEqual(new[] { "Rockstar Games" }, data.Publishers);
            CollectionAssert.AreEqual(new[] { "Grand Theft Auto" }, data.Series);
            Assert.AreEqual(97, data.CriticScore);
            Assert.AreEqual(87, data.CommunityScore);
            Assert.AreEqual(2008, data.ReleaseDate.Value.Year);
            Assert.AreEqual(4, data.ReleaseDate.Value.Month);
            StringAssert.Contains("t_cover_big_2x/co2lbd.jpg", data.CoverUrls[0]);
            StringAssert.Contains("t_1080p/ar5xx.jpg", data.BackgroundUrls[0]);
            CollectionAssert.AreEqual(new[] { "IGDB", "Wikipedia", "Subreddit" }, data.Links.Select(a => a.Name));
        }

        [Test]
        public void IgdbMatchesSteamGamesByAppIdAndOthersByExactName()
        {
            var bodies = new List<(string Url, string Body)>();
            var igdb = new IgdbMetadata(() => "id", () => "secret")
            {
                RequestSpacing = TimeSpan.Zero,
                Post = (url, body, headers) =>
                {
                    bodies.Add((url, body));
                    if (url.StartsWith("https://id.twitch.tv"))
                    {
                        StringAssert.Contains("client_secret=secret", url);
                        return @"{""access_token"":""tok"",""expires_in"":5000}";
                    }

                    Assert.AreEqual("Bearer tok", headers["Authorization"]);
                    Assert.AreEqual("id", headers["Client-ID"]);
                    if (url.EndsWith("external_games"))
                    {
                        return @"[{""game"":1234,""category"":1}]";
                    }

                    return body.StartsWith("search") ? @"[{""id"":1,""name"":""Grand Theft Auto IV: Something""}," + IgdbGame.TrimStart('[') : IgdbGame;
                }
            };

            Assert.IsTrue(igdb.IsReady);
            var steam = igdb.FindGame(new Game("Whatever") { PluginId = SteamLibrary.PluginId, GameId = "12210" }, CancellationToken.None);
            Assert.AreEqual(1234, (int)steam["id"]);
            StringAssert.Contains("uid = \"12210\"", bodies.First(a => a.Url.EndsWith("external_games")).Body);
            Assert.AreEqual(1, bodies.Count(a => a.Url.StartsWith("https://id.twitch.tv")), "the token is reused");

            var byName = igdb.FindGame(new Game("Grand Theft Auto® IV"), CancellationToken.None);
            Assert.AreEqual(1234, (int)byName["id"], "exact (normalized) name, not the near match listed first");
            Assert.IsNull(igdb.FindGame(new Game("Grand Theft"), CancellationToken.None));
            Assert.IsFalse(new IgdbMetadata(() => null, () => "x").IsReady);
        }

        internal const string LaunchBoxXml = @"<?xml version=""1.0"" standalone=""yes""?>
<LaunchBox>
  <Platform><Name>Windows</Name></Platform>
  <Game>
    <Name>Super Mario World</Name><DatabaseID>10</DatabaseID><Platform>Super Nintendo Entertainment System</Platform>
    <ReleaseDate>1990-11-21T00:00:00-05:00</ReleaseDate><ReleaseYear>1990</ReleaseYear>
    <Overview>Mario explores Dinosaur Land.</Overview><Developer>Nintendo EAD</Developer><Publisher>Nintendo</Publisher>
    <Genres>Platform; Adventure</Genres><CommunityRating>4.5</CommunityRating><CommunityRatingCount>200</CommunityRatingCount>
    <MaxPlayers>2</MaxPlayers><Cooperative>false</Cooperative><ESRB>E - Everyone</ESRB>
    <WikipediaURL>https://en.wikipedia.org/wiki/Super_Mario_World</WikipediaURL>
  </Game>
  <Game>
    <Name>Super Mario World</Name><DatabaseID>11</DatabaseID><Platform>Nintendo Game Boy Advance</Platform>
    <Overview>The GBA port.</Overview>
  </Game>
  <GameAlternateName><AlternateName>Super Mario Bros. 4</AlternateName><DatabaseID>10</DatabaseID></GameAlternateName>
  <GameImage><DatabaseID>10</DatabaseID><FileName>abc-01.jpg</FileName><Type>Box - Front</Type><Region>Japan</Region></GameImage>
  <GameImage><DatabaseID>10</DatabaseID><FileName>abc-02.jpg</FileName><Type>Box - Front</Type><Region>North America</Region></GameImage>
  <GameImage><DatabaseID>10</DatabaseID><FileName>abc-03.png</FileName><Type>Fanart - Background</Type></GameImage>
</LaunchBox>";

        [Test]
        public void LaunchBoxIndexesTheArchiveAndMatchesByPlatform()
        {
            using var temp = TempDirectory.Create();
            var zip = Path.Combine(temp.TempPath, "Metadata.zip");
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            using (var writer = new StreamWriter(archive.CreateEntry("Metadata.xml").Open()))
            {
                writer.Write(LaunchBoxXml);
            }

            var box = new LaunchBoxMetadata(Path.Combine(temp.TempPath, "lb", "metadata.db"));
            Assert.IsFalse(box.IsReady);
            Directory.CreateDirectory(Path.GetDirectoryName(box.DatabasePath));
            box.BuildDatabase(zip);
            Assert.IsTrue(box.IsReady);

            using var db = new GameDatabase(Path.Combine(temp.TempPath, "db"));
            db.OpenDatabase();
            Game On(string name, string platform, string spec)
            {
                var p = db.Platforms.FirstOrDefault(a => a.Name == platform);
                if (p == null)
                {
                    p = new Platform(platform) { SpecificationId = spec };
                    db.Platforms.Add(p);
                }
                var game = new Game(name) { PlatformIds = new List<Guid> { p.Id } };
                db.Games.Add(game);
                return db.Games[game.Id];
            }

            box = new LaunchBoxMetadata(box.DatabasePath, db);
            var snes = On("Super Mario World", "Nintendo SNES", "nintendo_super_nes");
            var data = box.Fetch(snes, CancellationToken.None);
            Assert.AreEqual("Mario explores Dinosaur Land.", data.Description);
            CollectionAssert.AreEqual(new[] { "Platform", "Adventure" }, data.Genres);
            CollectionAssert.AreEqual(new[] { "Nintendo EAD" }, data.Developers);
            Assert.AreEqual(new ReleaseDate(1990, 11, 21), data.ReleaseDate);
            Assert.AreEqual(90, data.CommunityScore);
            CollectionAssert.AreEqual(new[] { "Multiplayer" }, data.Features);
            CollectionAssert.AreEqual(new[] { "ESRB Everyone" }, data.AgeRatings);
            Assert.AreEqual(LaunchBoxMetadata.ImageUrl + "abc-02.jpg", data.CoverUrls[0], "North American box art first");
            Assert.AreEqual(LaunchBoxMetadata.ImageUrl + "abc-03.png", data.BackgroundUrls[0]);
            CollectionAssert.AreEqual(new[] { "LaunchBox", "Wikipedia" }, data.Links.Select(a => a.Name));

            var gba = On("Super Mario World", "Nintendo Game Boy Advance", "nintendo_gameboyadvance");
            Assert.AreEqual("The GBA port.", box.Fetch(gba, CancellationToken.None).Description);

            var alternate = On("Super Mario Bros 4", "Nintendo SNES", "nintendo_super_nes");
            Assert.AreEqual("Mario explores Dinosaur Land.", box.Fetch(alternate, CancellationToken.None)?.Description, "alternate names match");

            var wrongPlatform = On("Super Mario World", "Sega Genesis", "sega_genesis");
            Assert.IsNull(box.Fetch(wrongPlatform, CancellationToken.None));
        }

        private class FakeSource : IMetadataSource
        {
            public string Id { get; set; }
            public string Name => Id;
            public bool IsReady { get; set; } = true;
            public FetchedMetadata Data { get; set; }
            public int Calls { get; private set; }

            public FetchedMetadata Fetch(Game game, CancellationToken cancelToken)
            {
                Calls++;
                return Data;
            }
        }

        [Test]
        public void EachFieldComesFromTheFirstSourceThatHasIt()
        {
            using var temp = TempDirectory.Create();
            using var db = new GameDatabase(Path.Combine(temp.TempPath, "db"));
            db.OpenDatabase();
            var game = new Game("Test") { Description = "Mine" };
            db.Games.Add(game);

            var first = new FakeSource { Id = "a", Data = new FetchedMetadata { Description = "A", Genres = { "Action" }, Links = { new Link("A", "https://a.example") } } };
            var notReady = new FakeSource { Id = "x", IsReady = false, Data = new FetchedMetadata { Genres = { "Wrong" } } };
            var second = new FakeSource { Id = "b", Data = new FetchedMetadata { Genres = { "Puzzle" }, Developers = { "Dev B" }, Links = { new Link("A again", "https://a.example/") } } };
            var updater = new MetadataUpdater(db, new IMetadataSource[] { first, notReady, second }) { GetBytes = _ => null };

            Assert.AreEqual(MetadataResult.Updated, updater.Update(game));
            var saved = db.Games[game.Id];
            Assert.AreEqual("Mine", saved.Description, "what's there stays");
            CollectionAssert.AreEqual(new[] { "Action" }, saved.GenreIds.Select(a => db.Genres[a].Name), "the first source wins");
            CollectionAssert.AreEqual(new[] { "Dev B" }, saved.DeveloperIds.Select(a => db.Companies[a].Name), "later sources fill the rest");
            Assert.AreEqual(1, saved.Links.Count, "the same link isn't added twice");
            Assert.AreEqual(0, notReady.Calls);

            var none = new MetadataUpdater(db, new[] { new FakeSource { Id = "n" } });
            Assert.AreEqual(MetadataResult.NotFound, none.Update(new Game("Other")));
        }

        [Test]
        public void WhenTheFirstSourceHasNoMatchTheNextOneIsAsked()
        {
            using var temp = TempDirectory.Create();
            using var db = new GameDatabase(Path.Combine(temp.TempPath, "db"));
            db.OpenDatabase();
            var game = new Game("Twisted Metal 2");
            db.Games.Add(game);

            var igdb = new FakeSource { Id = "IGDB" };
            var launchBox = new FakeSource { Id = "LaunchBox", Data = new FetchedMetadata { Genres = { "Vehicular Combat" } } };
            var updater = new MetadataUpdater(db, new IMetadataSource[] { igdb, launchBox }) { GetBytes = _ => null };
            var report = new MetadataUpdater.MetadataReport();

            Assert.AreEqual(MetadataResult.Updated, updater.Update(game, report));
            Assert.AreEqual(1, igdb.Calls);
            CollectionAssert.AreEqual(new[] { "IGDB", "LaunchBox" }, report.Asked);
            CollectionAssert.AreEqual(new[] { "LaunchBox" }, report.Filled);
            CollectionAssert.AreEqual(new[] { "Vehicular Combat" }, db.Games[game.Id].GenreIds.Select(a => db.Genres[a].Name));
        }

        [Test]
        public void OverwriteReplacesValuesAndAFieldCanPreferASource()
        {
            using var temp = TempDirectory.Create();
            using var db = new GameDatabase(Path.Combine(temp.TempPath, "db"));
            db.OpenDatabase();
            var game = new Game("Twisted Metal 2") { Description = "Mine.", GenreIds = new List<Guid> { db.Genres.Add("Racing").Id } };
            db.Games.Add(game);

            var steam = new FakeSource { Id = "steam", Data = new FetchedMetadata { Description = "From Steam.", Genres = { "Action" }, CriticScore = 80 } };
            var igdb = new FakeSource { Id = "igdb", Data = new FetchedMetadata { Description = "From IGDB.", Genres = { "Vehicular Combat" }, CriticScore = 90 } };
            var updater = new MetadataUpdater(db, new IMetadataSource[] { steam, igdb }) { GetBytes = _ => null };

            // Only empty fields: what's there stays.
            Assert.AreEqual(MetadataResult.Updated, updater.Update(game, null, new MetadataDownloadOptions(), default));
            var saved = db.Games[game.Id];
            Assert.AreEqual("Mine.", saved.Description);
            CollectionAssert.AreEqual(new[] { "Racing" }, saved.GenreIds.Select(a => db.Genres[a].Name));
            Assert.AreEqual(80, saved.CriticScore);

            // Replace, with IGDB first for genres only.
            var options = new MetadataDownloadOptions
            {
                Overwrite = true,
                IsFieldEnabled = f => f is "Description" or "Genre" or "CriticScore",
                PreferredSource = new Dictionary<string, string> { ["Genre"] = "igdb" }
            };
            Assert.AreEqual(MetadataResult.Updated, updater.Update(saved, null, options, default));
            saved = db.Games[game.Id];
            Assert.AreEqual("From Steam.", saved.Description);
            CollectionAssert.AreEqual(new[] { "Vehicular Combat" }, saved.GenreIds.Select(a => db.Genres[a].Name));
            Assert.AreEqual(80, saved.CriticScore, "a value the first source has isn't replaced by a later source's");

            Assert.AreEqual(MetadataResult.NothingNew, updater.Update(saved, null, options, default), "the same values again change nothing");
        }
    }
}
