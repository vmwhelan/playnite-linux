using NUnit.Framework;
using Playnite.Emulators;
using Playnite.Linux;
using System.Collections.Generic;
using System.Linq;

namespace Playnite.Tests.Linux
{
    [TestFixture]
    public class EmulatorDownloadsTests
    {
        [Test]
        public void ListsEmulatorsPerPlatformWithLinuxDetails()
        {
            var detected = new List<DetectedEmulator>
            {
                new() { DefinitionId = "pcsx2", Source = EmulatorSource.Flatpak, FlatpakId = "net.pcsx2.PCSX2" },
                new() { DefinitionId = "duckstation", Source = EmulatorSource.Path },
            };

            var all = EmulatorDownloads.List(Emulation.Platforms, Emulation.Definitions, detected, linuxOnly: false);
            var linux = EmulatorDownloads.List(Emulation.Platforms, Emulation.Definitions, detected, linuxOnly: true);

            Assert.That(linux.Count, Is.LessThan(all.Count), "Windows-only emulators are left out with linuxOnly");
            Assert.That(linux.All(a => a.HasLinuxBuild));
            var ps2 = linux.Where(a => a.Platform == "Sony PlayStation 2").ToList();
            var pcsx2 = ps2.Single(a => a.Id == "pcsx2");
            Assert.That(pcsx2.Installed, Is.EqualTo("Flatpak"));
            Assert.That(pcsx2.FlathubUrl, Is.EqualTo("https://flathub.org/apps/net.pcsx2.PCSX2"));
            Assert.That(pcsx2.AppStreamUrl, Is.EqualTo("appstream://net.pcsx2.PCSX2"));
            Assert.That(pcsx2.Website, Does.StartWith("http"));
            Assert.That(linux.Where(a => a.Id == "duckstation").All(a => a.Installed == "installed"));
            Assert.That(linux.Where(a => a.Id == "dolphin").All(a => !a.IsInstalled));
            // An emulator for several platforms is listed under each, as upstream.
            Assert.That(all.Count(a => a.Id == "retroarch"), Is.GreaterThan(5));
            Assert.That(all.Select(a => a.Platform).ToList(), Is.Ordered.Using((IComparer<string>)System.StringComparer.CurrentCultureIgnoreCase));
        }
    }
}
