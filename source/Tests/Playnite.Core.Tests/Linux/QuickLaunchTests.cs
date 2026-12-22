using NUnit.Framework;
using Playnite.Linux;
using Playnite.SDK.Models;
using System;
using System.Linq;

namespace Playnite.Tests.Linux
{
    [TestFixture]
    public class QuickLaunchTests
    {
        [Test]
        public void RecentAndFavoritesLikeUpstream()
        {
            var games = new[]
            {
                new Game("Old") { IsInstalled = true, LastActivity = DateTime.Now.AddDays(-9) },
                new Game("New") { IsInstalled = true, LastActivity = DateTime.Now.AddDays(-1), Favorite = true },
                new Game("Gone") { IsInstalled = false, LastActivity = DateTime.Now, Favorite = true },
                new Game("Secret") { IsInstalled = true, Hidden = true, LastActivity = DateTime.Now.AddDays(-2), Favorite = true },
                new Game("Never") { IsInstalled = true, Favorite = true },
            };

            CollectionAssert.AreEqual(new[] { "New", "Secret", "Old" }, QuickLaunch.Recent(games, 10, true).Select(a => a.Name));
            CollectionAssert.AreEqual(new[] { "New" }, QuickLaunch.Recent(games, 1, false).Select(a => a.Name));
            CollectionAssert.IsEmpty(QuickLaunch.Recent(games, 0, true));
            CollectionAssert.AreEqual(new[] { "Never", "New" }, QuickLaunch.Favorites(games, false).Select(a => a.Name), "installed only, hidden left out");
        }
    }
}
