using NUnit.Framework;
using Playnite.Common;
using Playnite.Database;
using Playnite.Libraries;
using Playnite.Metadata;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Playnite.Tests.Linux
{
    [TestFixture]
    public class SteamStoreMetadataTests
    {
        private const string Details = @"{""620"":{""success"":true,""data"":{
            ""name"":""Portal 2"",
            ""about_the_game"":""<h2>Story</h2><p>Test subjects.</p>"",
            ""developers"":[""Valve""],""publishers"":[""Valve""],
            ""genres"":[{""id"":""1"",""description"":""Action""},{""id"":""25"",""description"":""Adventure""}],
            ""categories"":[{""id"":2,""description"":""Single-player""},{""id"":9,""description"":""Co-op""}],
            ""release_date"":{""coming_soon"":false,""date"":""18 Apr, 2011""},
            ""metacritic"":{""score"":95},
            ""website"":""http://www.thinkwithportals.com/""}}}";

        [TestCase("18 Apr, 2011", 2011, 4, 18)]
        [TestCase("Apr 18, 2011", 2011, 4, 18)]
        [TestCase("Apr 2011", 2011, 4, null)]
        [TestCase("2011", 2011, null, null)]
        public void ParsesSteamReleaseDates(string text, int year, int? month, int? day)
        {
            var date = SteamStoreMetadata.ParseReleaseDate(text).Value;
            Assert.AreEqual(year, date.Year);
            Assert.AreEqual(month, date.Month);
            Assert.AreEqual(day, date.Day);
        }

        [Test]
        public void IgnoresUnknownReleaseDates()
        {
            Assert.IsNull(SteamStoreMetadata.ParseReleaseDate("Coming soon"));
            Assert.IsNull(SteamStoreMetadata.ParseReleaseDate(null));
        }

        [Test]
        public void NormalizesNames()
        {
            Assert.AreEqual(SteamStoreMetadata.NormalizeName("The Witcher® 3: Wild Hunt"), SteamStoreMetadata.NormalizeName("the witcher 3 wild hunt"));
            Assert.AreNotEqual(SteamStoreMetadata.NormalizeName("Portal"), SteamStoreMetadata.NormalizeName("Portal 2"));
        }

        [Test]
        public void FillsOnlyEmptyFieldsOfSteamGame()
        {
            using (var temp = TempDirectory.Create())
            using (var db = new GameDatabase(Path.Combine(temp.TempPath, "db")))
            {
                db.OpenDatabase();
                var game = new Game("Portal 2") { PluginId = SteamLibrary.PluginId, GameId = "620", CriticScore = 50 };
                db.Games.Add(game);

                var requests = new List<string>();
                var metadata = new SteamStoreMetadata(db)
                {
                    GetText = url => { requests.Add(url); return Details; },
                    GetBytes = url => url.Contains("library_600x900.jpg") ? File.ReadAllBytes(CreatePng(temp.TempPath)) : null
                };

                Assert.AreEqual(MetadataResult.Updated, metadata.Update(game));
                Assert.AreEqual(1, requests.Count, "Steam games need no search");
                StringAssert.Contains("appids=620", requests[0]);

                var saved = db.Games[game.Id];
                StringAssert.Contains("Test subjects", saved.Description);
                CollectionAssert.AreEquivalent(new[] { "Action", "Adventure" }, saved.GenreIds.Select(a => db.Genres[a].Name));
                CollectionAssert.AreEquivalent(new[] { "Valve" }, saved.DeveloperIds.Select(a => db.Companies[a].Name));
                CollectionAssert.AreEquivalent(new[] { "Single-player", "Co-op" }, saved.FeatureIds.Select(a => db.Features[a].Name));
                Assert.AreEqual(2011, saved.ReleaseDate.Value.Year);
                Assert.AreEqual(50, saved.CriticScore, "existing values are kept");
                CollectionAssert.Contains(saved.Links.Select(a => a.Url).ToList(), "http://www.thinkwithportals.com/");
                Assert.IsTrue(File.Exists(db.GetFullFilePath(saved.CoverImage)), "cover stored in the library");
                Assert.IsNull(saved.BackgroundImage, "missing images are skipped");

                // A second run has nothing new to add.
                Assert.AreEqual(MetadataResult.NothingNew, metadata.Update(saved));
            }
        }

        [Test]
        public void SkipsFieldsSwitchedOff()
        {
            using (var temp = TempDirectory.Create())
            using (var db = new GameDatabase(Path.Combine(temp.TempPath, "db")))
            {
                db.OpenDatabase();
                var game = new Game("Portal 2") { PluginId = SteamLibrary.PluginId, GameId = "620" };
                db.Games.Add(game);
                var metadata = new SteamStoreMetadata(db)
                {
                    GetText = _ => Details,
                    GetBytes = _ => null,
                    IsFieldEnabled = field => field is "Genre" or "Developer"
                };

                Assert.AreEqual(MetadataResult.Updated, metadata.Update(game));
                var saved = db.Games[game.Id];
                Assert.IsTrue(saved.GenreIds?.Count > 0 && saved.DeveloperIds?.Count > 0);
                Assert.IsNull(saved.Description);
                Assert.IsNull(saved.PublisherIds);
                Assert.IsNull(saved.ReleaseDate);
                Assert.IsNull(saved.CriticScore);
                Assert.IsTrue(saved.Links == null || saved.Links.Count == 0);
            }
        }

        [Test]
        public void FindsOtherGamesByExactName()
        {
            using (var temp = TempDirectory.Create())
            using (var db = new GameDatabase(Path.Combine(temp.TempPath, "db")))
            {
                db.OpenDatabase();
                var game = new Game("PORTAL 2™");
                db.Games.Add(game);
                var metadata = new SteamStoreMetadata(db)
                {
                    GetText = url => url.Contains("storesearch")
                        ? @"{""total"":2,""items"":[{""type"":""app"",""name"":""Portal 2 - Soundtrack"",""id"":1},{""type"":""app"",""name"":""Portal 2"",""id"":620}]}"
                        : Details,
                    GetBytes = _ => null
                };

                Assert.AreEqual("620", metadata.FindAppId(game));
                Assert.AreEqual(MetadataResult.Updated, metadata.Update(game));

                var other = new Game("Not A Real Game");
                db.Games.Add(other);
                metadata.GetText = url => @"{""total"":1,""items"":[{""type"":""app"",""name"":""Not A Real Game 2"",""id"":5}]}";
                Assert.AreEqual(MetadataResult.NotFound, metadata.Update(other), "near matches are not used");
            }
        }

        private static string CreatePng(string dir)
        {
            // 1x1 PNG
            var path = Path.Combine(dir, "cover.png");
            File.WriteAllBytes(path, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="));
            return path;
        }
    }
}
