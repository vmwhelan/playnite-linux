using NUnit.Framework;
using Playnite.Libraries;
using Playnite.Metadata;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Playnite.Tests.Linux
{
    [TestFixture]
    public class SteamGridDbTests
    {
        private static SteamGridDbMetadata Source(List<string> asked, Dictionary<string, string> replies, string key = "secret-key")
        {
            return new SteamGridDbMetadata(() => key)
            {
                RequestSpacing = TimeSpan.Zero,
                Get = (url, apiKey) =>
                {
                    Assert.AreEqual("secret-key", apiKey);
                    var path = url.Substring(SteamGridDbMetadata.ApiUrl.Length);
                    asked.Add(path);
                    var match = replies.FirstOrDefault(a => path.StartsWith(a.Key, StringComparison.Ordinal));
                    return match.Value;
                }
            };
        }

        private static string Images(params (string Url, int Score)[] images) =>
            "{\"success\":true,\"data\":[" + string.Join(",", images.Select(a => $"{{\"url\":\"{a.Url}\",\"score\":{a.Score}}}")) + "]}";

        [Test]
        public void SteamGamesByAppIdOthersByNameAndYear()
        {
            var asked = new List<string>();
            var replies = new Dictionary<string, string>
            {
                ["games/steam/620"] = "{\"success\":true,\"data\":{\"id\":1234,\"name\":\"Portal 2\"}}",
                ["games/id/1234"] = "{\"success\":true,\"data\":{\"id\":1234,\"name\":\"Portal 2\"}}",
                ["games/id/77"] = "{\"success\":true,\"data\":{\"id\":77,\"name\":\"Nebula Drift\"}}",
                ["search/autocomplete/Nebula%20Drift"] = "{\"success\":true,\"data\":[" +
                    "{\"id\":76,\"name\":\"Nebula Drift\",\"release_date\":1000000000}," +
                    "{\"id\":77,\"name\":\"Nebula Drift\",\"release_date\":1320000000}," +
                    "{\"id\":78,\"name\":\"Nebula Drift 2\"}]}",
                ["grids/game/1234"] = Images(("https://cdn/low.png", 1), ("https://cdn/best.png", 9)),
                ["heroes/game/1234"] = Images(("https://cdn/hero.png", 0)),
                ["icons/game/1234"] = Images(("https://cdn/icon.png", 0)),
                ["grids/game/77"] = Images(("https://cdn/n.png", 0)),
                ["heroes/game/77"] = "{\"success\":true,\"data\":[]}",
                ["icons/game/77"] = "{\"success\":true,\"data\":[]}",
            };
            var source = Source(asked, replies);

            var portal = source.Fetch(new Game("Portal 2") { PluginId = SteamLibrary.PluginId, GameId = "620" }, CancellationToken.None);
            CollectionAssert.AreEqual(new[] { "https://cdn/best.png", "https://cdn/low.png" }, portal.CoverUrls, "best score first");
            CollectionAssert.AreEqual(new[] { "https://cdn/hero.png" }, portal.BackgroundUrls);
            CollectionAssert.AreEqual(new[] { "https://cdn/icon.png" }, portal.IconUrls);
            Assert.That(asked.Single(a => a.StartsWith("grids/")), Does.Contain("dimensions=600x900").And.Contain("nsfw=false").And.Contain("humor=false"));

            asked.Clear();
            var nebula = source.Fetch(new Game("Nebula Drift") { ReleaseDate = new ReleaseDate(2011) }, CancellationToken.None);
            Assert.AreEqual("Nebula Drift", nebula.Name);
            CollectionAssert.AreEqual(new[] { "https://cdn/n.png" }, nebula.CoverUrls, "the 2011 release, not the 2001 one");
            Assert.That(asked, Has.None.StartsWith("games/steam"));

            Assert.IsNull(source.Fetch(new Game("Unknown Game"), CancellationToken.None));
            var results = source.Search("Nebula Drift", CancellationToken.None);
            Assert.AreEqual(3, results.Count);
            Assert.AreEqual("Nebula Drift (2011)", results[1].Title);
        }

        [Test]
        public void NotReadyWithoutAKey()
        {
            Assert.IsFalse(new SteamGridDbMetadata(() => " ").IsReady);
            Assert.IsTrue(new SteamGridDbMetadata(() => "k").IsReady);
        }
    }
}
