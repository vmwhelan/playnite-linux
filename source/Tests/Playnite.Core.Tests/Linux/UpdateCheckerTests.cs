using NUnit.Framework;
using Playnite.Linux;

namespace Playnite.Tests.Linux
{
    [TestFixture]
    public class UpdateCheckerTests
    {
        [TestCase("0.2.1", "0.2.0", true)]
        [TestCase("v0.3.0", "0.2.9", true)]
        [TestCase("0.10.0", "0.9.0", true)]
        [TestCase("0.2.0", "0.2.0", false)]
        [TestCase("0.2.0", "0.2.1", false)]
        [TestCase("0.2.0", "0.2.0-dev.3", false)]
        [TestCase("0.2.1", "0.2.0-dev.3", true)]
        [TestCase("0.2.0", null, true)]
        [TestCase("nonsense", "0.2.0", false)]
        public void ComparesVersions(string latest, string current, bool newer)
        {
            Assert.That(UpdateChecker.IsNewer(latest, current), Is.EqualTo(newer));
        }

        [Test]
        public void ReadsGitHubRelease()
        {
            var json = "{\"tag_name\":\"v0.2.1\",\"html_url\":\"https://github.com/vmwhelan/playnite-linux/releases/tag/v0.2.1\",\"assets\":[]}";
            var release = UpdateChecker.Parse(json, "0.2.0");
            Assert.That(release.Version, Is.EqualTo("0.2.1"));
            Assert.That(release.Url, Does.EndWith("/v0.2.1"));
            Assert.That(release.IsNewer, Is.True);
            Assert.That(UpdateChecker.Parse("{\"message\":\"Not Found\"}", "0.2.0"), Is.Null);
        }
    }
}
