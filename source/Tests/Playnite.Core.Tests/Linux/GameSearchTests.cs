using NUnit.Framework;
using Playnite.Linux;
using Playnite.SDK.Models;
using System;
using System.Linq;

namespace Playnite.Tests.Linux
{
    [TestFixture]
    public class GameSearchTests
    {
        private static Game G(string name, bool installed = true, bool hidden = false, int? playedDaysAgo = null) => new Game(name)
        {
            IsInstalled = installed,
            Hidden = hidden,
            LastActivity = playedDaysAgo is int d ? DateTime.Now.AddDays(-d) : null
        };

        [Test]
        public void MatchesLikeUpstream()
        {
            Assert.IsTrue(GameSearch.Matches("gtav", "Grand Theft Auto V"), "initials");
            Assert.IsTrue(GameSearch.Matches("theft auto", "Grand Theft Auto V"), "every word somewhere");
            Assert.IsTrue(GameSearch.Matches("Hollow Knigt", "Hollow Knight"), "a typo");
            Assert.IsTrue(GameSearch.Matches("pokemon", "Pokémon Emerald"), "accents ignored");
            Assert.IsFalse(GameSearch.Matches("portal", "Grand Theft Auto V"));
            Assert.IsTrue(GameSearch.Matches("", "Anything"));
        }

        [Test]
        public void FindsClosestFirstAndRecentWhenEmpty()
        {
            var games = new[]
            {
                G("Portal 2", playedDaysAgo: 3), G("Portal", playedDaysAgo: 1), G("Portal Knights", installed: false),
                G("Secret Portal", hidden: true), G("Hades", playedDaysAgo: 2), G("Celeste")
            };

            CollectionAssert.AreEqual(new[] { "Portal", "Portal 2" }, GameSearch.Find(games, "portal", false, false).Select(a => a.Name));
            CollectionAssert.AreEqual(new[] { "Portal", "Portal 2", "Secret Portal", "Portal Knights" },
                GameSearch.Find(games, "portal", true, true).Select(a => a.Name));
            CollectionAssert.AreEqual(new[] { "Portal", "Hades", "Portal 2" }, GameSearch.Find(games, " ", false, true).Select(a => a.Name),
                "nothing typed: recently played");
        }
    }
}
