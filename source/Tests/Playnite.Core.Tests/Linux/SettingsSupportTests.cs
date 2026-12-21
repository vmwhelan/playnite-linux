using NUnit.Framework;
using Playnite.Common;
using Playnite.Database;
using Playnite.Libraries;
using Playnite.Linux;
using Playnite.SDK.Models;
using System.IO;

namespace Playnite.Tests.Linux
{
    [TestFixture]
    public class SettingsSupportTests
    {
        [Test]
        public void AutostartEntryIsAddedAndRemoved()
        {
            using (var temp = TempDirectory.Create())
            {
                var path = Path.Combine(temp.TempPath, "autostart", Autostart.FileName);
                Assert.IsFalse(Autostart.IsEnabled(path));

                Autostart.Set(true, "\"/opt/playnite/Playnite.UI\"", path);
                Assert.IsTrue(Autostart.IsEnabled(path));
                var entry = File.ReadAllText(path);
                StringAssert.StartsWith("[Desktop Entry]", entry);
                StringAssert.Contains("Exec=\"/opt/playnite/Playnite.UI\"", entry);
                StringAssert.Contains("Type=Application", entry);

                Autostart.Set(false, path: path);
                Assert.IsFalse(Autostart.IsEnabled(path));
                Autostart.Set(false, path: path); // removing twice is fine
            }
        }

        [Test]
        public void FillsMissingSortingNames()
        {
            using (var temp = TempDirectory.Create())
            using (var db = new GameDatabase(Path.Combine(temp.TempPath, "db")))
            {
                db.OpenDatabase();
                var witcher = new Game("The Witcher 3: Wild Hunt");
                var portal = new Game("Portal");
                var custom = new Game("The Room") { SortingName = "My Room" };
                db.Games.Add(new[] { witcher, portal, custom });

                Assert.AreEqual(1, SortingNames.FillMissing(db, SortingNames.DefaultArticles));
                Assert.AreEqual("Witcher 03: Wild Hunt", db.Games[witcher.Id].SortingName);
                Assert.IsNull(db.Games[portal.Id].SortingName, "names that sort as they are stay empty");
                Assert.AreEqual("My Room", db.Games[custom.Id].SortingName, "existing sorting names are kept");

                var other = new Game("A Hat in Time");
                db.Games.Add(other);
                Assert.AreEqual(0, SortingNames.FillMissing(db, new[] { "The" }), "only the listed articles are removed");
            }
        }
    }
}
