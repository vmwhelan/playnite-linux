using NUnit.Framework;
using Playnite.Common;
using Playnite.Database;
using Playnite.Emulators;
using Playnite.Linux;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Playnite.Tests.Linux
{
    /// <summary>Emulators on Linux: detection, upstream definitions as runnable profiles, ES-DE folders, ROM import.</summary>
    [TestFixture]
    public class EmulatorTests
    {
        private static void Executable(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "#!/bin/sh\n");
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        private static void Touch(string path, string content = "rom")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, content);
        }

        /// <summary>A home folder with a bin folder standing in for PATH.</summary>
        private static EmulatorEnvironment Environment(string home)
        {
            var bin = Path.Combine(home, "bin");
            return new EmulatorEnvironment
            {
                Home = home,
                FindInPath = name => File.Exists(Path.Combine(bin, name)) ? Path.Combine(bin, name) : null
            };
        }

        [Test]
        public void DetectsProgramsFlatpaksAndAppImages()
        {
            using var temp = TempDirectory.Create();
            var home = temp.TempPath;
            var env = Environment(home);
            Executable(Path.Combine(home, "bin", "Ryujinx"));
            Executable(Path.Combine(home, "bin", "xenia_canary"));
            Executable(Path.Combine(home, "bin", "flatpak"));
            Directory.CreateDirectory(Path.Combine(home, ".local", "share", "flatpak", "app", "net.pcsx2.PCSX2"));
            Executable(Path.Combine(home, "Applications", "rpcs3-v0.0.36-17712-linux64.AppImage"));
            Executable(Path.Combine(home, "Applications", "Unrelated-1.0.AppImage"));

            var found = LinuxEmulators.Detect(Emulation.Definitions, env);
            CollectionAssert.AreEquivalent(new[] { "ryujinx", "xenia", "pcsx2", "rpcs3" }, found.Select(a => a.DefinitionId));

            var ryujinx = found.Single(a => a.DefinitionId == "ryujinx");
            Assert.AreEqual(EmulatorSource.Path, ryujinx.Source);
            var profile = ryujinx.Profiles.Single();
            Assert.AreEqual("--fullscreen \"{ImagePath}\"", profile.Arguments);
            CollectionAssert.Contains(profile.Platforms, "nintendo_switch");
            CollectionAssert.Contains(profile.ImageExtensions, "nsp");

            // Upstream's Xenia "Default" points at the original Xenia's .exe; Canary is the one packaged for Linux.
            Assert.AreEqual(new[] { "Canary" }, found.Single(a => a.DefinitionId == "xenia").Profiles.Select(a => a.Name).ToArray());

            var pcsx2 = found.Single(a => a.DefinitionId == "pcsx2");
            Assert.AreEqual(EmulatorSource.Flatpak, pcsx2.Source);
            Assert.AreEqual(Path.Combine(home, "bin", "flatpak"), pcsx2.Executable);
            Assert.AreEqual("run net.pcsx2.PCSX2", pcsx2.ArgumentsPrefix);

            var rpcs3 = found.Single(a => a.DefinitionId == "rpcs3");
            Assert.AreEqual(EmulatorSource.Folder, rpcs3.Source);
            Assert.AreEqual("--no-gui \"{ImagePath}\"", rpcs3.Profiles.Single().Arguments);
        }

        [Test]
        public void RetroArchGetsAProfilePerInstalledCore()
        {
            using var temp = TempDirectory.Create();
            var home = temp.TempPath;
            var env = Environment(home);
            Executable(Path.Combine(home, "bin", "retroarch"));
            var cores = Path.Combine(home, "cores here");
            Touch(Path.Combine(cores, "snes9x_libretro.so"));
            Touch(Path.Combine(cores, "mupen64plus_next_libretro.so"));
            Touch(Path.Combine(home, ".config", "retroarch", "retroarch.cfg"), $"video_driver = \"vulkan\"\nlibretro_directory = \"~/cores here\"\n");

            var retroarch = LinuxEmulators.Detect(Emulation.Definitions, env).Single();
            var snes = retroarch.Profiles.Single(a => a.Name == "Snes9x");
            Assert.AreEqual($"-f -L \"{Path.Combine(cores, "snes9x_libretro.so")}\" \"{{ImagePath}}\"", snes.Arguments);
            CollectionAssert.Contains(snes.Platforms, "nintendo_super_nes");
            CollectionAssert.AreEquivalent(new[] { "Snes9x", "Mupen64Plus-Next" }, retroarch.Profiles.Select(a => a.Name));
        }

        [Test]
        public void CreatedEmulatorsStartWithUpstreamsEmulatorCode()
        {
            using var temp = TempDirectory.Create();
            using var db = new GameDatabase(Path.Combine(temp.TempPath, "db"));
            db.OpenDatabase();
            var detected = new DetectedEmulator
            {
                DefinitionId = "pcsx2",
                Name = "PCSX2",
                Source = EmulatorSource.Flatpak,
                Executable = "/usr/bin/flatpak",
                ArgumentsPrefix = "run net.pcsx2.PCSX2",
                Profiles = { new DetectedEmulatorProfile { Name = "Default", Arguments = "-fullscreen \"{ImagePath}\"", Platforms = { "sony_playstation2" }, ImageExtensions = { "iso", "chd" } } }
            };

            Assert.IsFalse(LinuxEmulators.IsAdded(detected, db));
            var emulator = LinuxEmulators.CreateEmulator(detected, db);
            db.Emulators.Add(emulator);
            Assert.IsTrue(LinuxEmulators.IsAdded(detected, db));

            var profile = emulator.CustomProfiles.Single();
            Assert.AreEqual("pcsx2", emulator.BuiltInConfigId);
            Assert.AreEqual("run net.pcsx2.PCSX2 -fullscreen \"{ImagePath}\"", profile.Arguments);
            Assert.AreEqual("sony_playstation2", db.Platforms[profile.Platforms.Single()].SpecificationId);

            var expanded = profile.ExpandVariables(new Game("x"), null, "/roms/ps2/Some Game (USA).chd");
            CollectionAssert.AreEqual(new[] { "run", "net.pcsx2.PCSX2", "-fullscreen", "/roms/ps2/Some Game (USA).chd" },
                ProgramScannerTests.ParseLikeDotNet(expanded.Arguments));
            Assert.AreEqual("/usr/bin/flatpak", expanded.Executable);
        }

        [Test]
        public void ReadsEsDeSystemsAndItsEmulatorChoice()
        {
            using var temp = TempDirectory.Create();
            var home = temp.TempPath;
            var esde = Path.Combine(home, "ES-DE");
            Touch(Path.Combine(esde, "settings", "es_settings.xml"), "<?xml version=\"1.0\"?>\n<string name=\"ROMDirectory\" value=\"\" />\n");
            Touch(Path.Combine(esde, "gamelists", "n3ds", "gamelist.xml"),
                "<?xml version=\"1.0\"?>\n<alternativeEmulator>\n\t<label>Azahar (Standalone)</label>\n</alternativeEmulator>\n<gameList />\n");
            var roms = Path.Combine(home, "ROMs");
            Touch(Path.Combine(roms, "n3ds", "Game.cci"));
            Touch(Path.Combine(roms, "snes", "Game (USA).zip"));
            Touch(Path.Combine(roms, "ps3", "systeminfo.txt"));   // created by ES-DE, no games
            Touch(Path.Combine(roms, "notasystem", "x.bin"));

            Assert.AreEqual(esde, EsDe.FindDataFolder(home));
            Assert.AreEqual(roms, EsDe.FindRomFolder(esde, home));
            var systems = EsDe.ListSystems(esde, roms);
            CollectionAssert.AreEqual(new[] { "n3ds", "snes" }, systems.Select(a => a.Name));
            Assert.AreEqual("Azahar (Standalone)", systems[0].AlternativeEmulator);
            Assert.AreEqual("nintendo_super_nes", systems[1].PlatformId);

            using var db = new GameDatabase(Path.Combine(temp.TempPath, "db"));
            db.OpenDatabase();
            var retroarch = LinuxEmulators.CreateEmulator(new DetectedEmulator
            {
                DefinitionId = "retroarch", Name = "RetroArch", Executable = "/usr/bin/retroarch",
                Profiles =
                {
                    new DetectedEmulatorProfile { Name = "bsnes", Arguments = "a", Platforms = { "nintendo_super_nes" }, ImageExtensions = { "zip" } },
                    new DetectedEmulatorProfile { Name = "Snes9x", Arguments = "b", Platforms = { "nintendo_super_nes" }, ImageExtensions = { "zip" } },
                    new DetectedEmulatorProfile { Name = "Citra", Arguments = "c", Platforms = { "nintendo_3ds" }, ImageExtensions = { "cci" } }
                }
            }, db);
            var azahar = LinuxEmulators.CreateEmulator(new DetectedEmulator
            {
                DefinitionId = "azahar", Name = "Azahar", Executable = "/usr/bin/azahar",
                Profiles = { new DetectedEmulatorProfile { Name = "Default", Arguments = "\"{ImagePath}\"", Platforms = { "nintendo_3ds" }, ImageExtensions = { "cci" } } }
            }, db);
            db.Emulators.Add(retroarch);
            db.Emulators.Add(azahar);

            var (n3dsEmulator, _) = EsDe.ChooseProfile(systems[0], db.Emulators, db);
            Assert.AreEqual("Azahar", n3dsEmulator.Name);
            var (snesEmulator, snesProfile) = EsDe.ChooseProfile(systems[1], db.Emulators, db);
            Assert.AreEqual("RetroArch", snesEmulator.Name);
            Assert.AreEqual("Snes9x", snesProfile.Name, "ES-DE's default core comes first");

            var configs = EmulatedImport.ConfigsFromEsDe(esde, roms, db, db.GameScanners);
            CollectionAssert.AreEqual(new[] { "ES-DE: n3ds", "ES-DE: snes" }, configs.Select(a => a.Name));
            Assert.AreEqual("nintendo_super_nes", db.Platforms[configs[1].OverridePlatformId].SpecificationId, "the system folder sets the platform");
            db.GameScanners.Add(configs[0]);
            Assert.AreEqual(1, EmulatedImport.ConfigsFromEsDe(esde, roms, db, db.GameScanners).Count, "systems set up already are left out");
        }

        [Test]
        public void ImportsScannedRomsWithEsDeArtworkAndSkipsThemNextTime()
        {
            using var temp = TempDirectory.Create();
            var home = temp.TempPath;
            var esde = Path.Combine(home, "ES-DE");
            var roms = Path.Combine(home, "ROMs");
            Touch(Path.Combine(roms, "psx", "Cool Game (USA).cue"), "FILE \"Cool Game (USA).bin\" BINARY\n  TRACK 01 MODE2/2352\n    INDEX 01 00:00:00\n");
            Touch(Path.Combine(roms, "psx", "Cool Game (USA).bin"));
            Touch(Path.Combine(roms, "psx", "Other Game (Europe).chd"));
            Touch(Path.Combine(esde, "downloaded_media", "psx", "covers", "Cool Game (USA).png"), "png");

            using var db = new GameDatabase(Path.Combine(temp.TempPath, "db"));
            db.OpenDatabase();
            var emulator = LinuxEmulators.CreateEmulator(new DetectedEmulator
            {
                DefinitionId = "duckstation", Name = "DuckStation", Executable = "/usr/bin/duckstation-qt",
                Profiles = { new DetectedEmulatorProfile { Name = "Default", Arguments = "\"{ImagePath}\"", Platforms = { "sony_playstation" }, ImageExtensions = { "cue", "bin", "chd" } } }
            }, db);
            db.Emulators.Add(emulator);
            var config = new GameScannerConfig
            {
                Name = "psx", Directory = Path.Combine(roms, "psx"), EmulatorId = emulator.Id,
                EmulatorProfileId = emulator.CustomProfiles[0].Id, MergeRelatedFiles = true, ScanSubfolders = true, InGlobalUpdate = true
            };
            Assert.IsNull(EmulatedImport.Validate(config, db));

            var scanned = EmulatedImport.Scan(new[] { config }, db, CancellationToken.None, out var platforms, out var regions);
            CollectionAssert.AreEquivalent(new[] { "Cool Game", "Other Game" }, scanned.Select(a => a.Name));
            Assert.AreEqual(1, scanned.Single(a => a.Name == "Cool Game").Roms.Count, "the .bin belongs to the .cue");

            var added = EmulatedImport.Import(scanned, platforms, regions, db, esde, roms);
            Assert.AreEqual(2, added.Count);
            var cool = db.Games.Single(a => a.Name == "Cool Game");
            Assert.AreEqual(GameActionType.Emulator, cool.GameActions.Single().Type);
            Assert.AreEqual(emulator.Id, cool.GameActions.Single().EmulatorId);
            Assert.AreEqual("sony_playstation", db.Platforms[cool.PlatformIds.Single()].SpecificationId);
            Assert.AreEqual("USA", db.Regions[cool.RegionIds.Single()].Name);
            Assert.IsTrue(cool.IsInstalled);
            Assert.AreEqual(Path.Combine(roms, "psx"), cool.InstallDirectory.TrimEnd('/'));
            Assert.AreEqual("{InstallDir}/Cool Game (USA).cue", cool.Roms.Single().Path, "upstream stores ROMs relative to the game's folder");
            Assert.IsFalse(cool.CoverImage.IsNullOrEmpty());
            Assert.IsTrue(File.Exists(db.GetFullFilePath(cool.CoverImage)));
            Assert.IsTrue(db.Games.Single(a => a.Name == "Other Game").CoverImage.IsNullOrEmpty());

            db.GameScanners.Add(config);
            Touch(Path.Combine(roms, "psx", "New Game (Japan).chd"));
            var updated = EmulatedImport.UpdateAll(db, CancellationToken.None, home: home);
            Assert.AreEqual(new[] { "New Game" }, updated.Select(a => a.Name).ToArray(), "Update All adds only new ROMs");
            Assert.AreEqual(3, db.Games.Count);
        }
    }
}
