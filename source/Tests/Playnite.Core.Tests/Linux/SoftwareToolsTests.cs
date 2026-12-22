using NUnit.Framework;
using Playnite.Linux;
using Playnite.SDK.Models;

namespace Playnite.Tests.Linux
{
    [TestFixture]
    public class SoftwareToolsTests
    {
        [Test]
        public void ExplainsWhyAToolCantStart()
        {
            Assert.That(SoftwareTools.Problem(new AppSoftware("Script") { AppType = AppSoftwareType.Script, Path = "x" }), Does.Contain("script"));
            Assert.That(SoftwareTools.Problem(new AppSoftware("Empty")), Does.Contain("no program"));
            Assert.That(SoftwareTools.Problem(new AppSoftware("Gone") { Path = "/no/such/program" }), Does.Contain("doesn't exist"));
            Assert.IsNull(SoftwareTools.Problem(new AppSoftware("Shell") { Path = "/bin/sh" }));
            Assert.IsNull(SoftwareTools.Problem(new AppSoftware("On PATH") { Path = "lutris" }), "a name is looked up on PATH when started");
            Assert.IsNull(SoftwareTools.Problem(new AppSoftware("Link") { Path = "steam://open/main" }));
        }

        [Test]
        public void BuildRecordsItsCommit()
        {
            Assert.That(AppInfo.Commit, Is.Null.Or.Length.InRange(7, 8));
        }
    }
}
