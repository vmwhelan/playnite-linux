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
        public void ExcludedRomsAndFoldersAreSkippedByLaterScans()
        {
            using var temp = TempDirectory.Create();
            var roms = Path.Combine(temp.TempPath, "ROMs", "psx");
            Touch(Path.Combine(roms, "Keep (USA).chd"));
            Touch(Path.Combine(roms, "Demo Disc (USA).chd"));
            Touch(Path.Combine(roms, "Betas", "Proto One (USA).chd"));
            Touch(Path.Combine(roms, "Betas", "Proto Two (USA).chd"));

            using var db = new GameDatabase(Path.Combine(temp.TempPath, "db"));
            db.OpenDatabase();
            var emulator = LinuxEmulators.CreateEmulator(new DetectedEmulator
            {
                DefinitionId = "duckstation", Name = "DuckStation", Executable = "/usr/bin/duckstation-qt",
                Profiles = { new DetectedEmulatorProfile { Name = "Default", Arguments = "\"{ImagePath}\"", Platforms = { "sony_playstation" }, ImageExtensions = { "chd" } } }
            }, db);
            db.Emulators.Add(emulator);
            var config = new GameScannerConfig
            {
                Name = "psx", Directory = roms, EmulatorId = emulator.Id,
                EmulatorProfileId = emulator.CustomProfiles[0].Id, ScanSubfolders = true
            };

            var scanned = EmulatedImport.Scan(new[] { config }, db, CancellationToken.None, out _, out _);
            Assert.AreEqual(4, scanned.Count);
            string Rom(string name) => scanned.Single(a => a.Name == name).Roms.Single().Path;

            CollectionAssert.AreEqual(new[] { "Demo Disc (USA).chd" }, EmulatedImport.AddExclusions(config, roms, new[] { Rom("Demo Disc") }, folders: false));
            CollectionAssert.AreEqual(new[] { "Betas" }, EmulatedImport.AddExclusions(config, roms, new[] { Rom("Proto One"), Rom("Proto Two") }, folders: true),
                "one entry for a folder, however many of its ROMs");
            CollectionAssert.IsEmpty(EmulatedImport.AddExclusions(config, roms, new[] { Rom("Keep") }, folders: true), "a ROM in the scanned folder itself has no folder to exclude");
            CollectionAssert.IsEmpty(EmulatedImport.AddExclusions(config, roms, new[] { Rom("Demo Disc") }, folders: false), "already excluded");
            CollectionAssert.IsEmpty(EmulatedImport.AddExclusions(config, roms, new[] { "/elsewhere/Other.chd" }, folders: false), "outside the scanned folder");

            var again = EmulatedImport.Scan(new[] { config }, db, CancellationToken.None, out _, out _);
            CollectionAssert.AreEqual(new[] { "Keep" }, again.Select(a => a.Name));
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

        [Test]
        public void BringsInEsDeGamelistsCollectionsAndCustomSystems()
        {
            using var temp = TempDirectory.Create();
            var home = temp.TempPath;
            var esde = Path.Combine(home, "ES-DE");
            var roms = Path.Combine(home, "ROMs");
            Touch(Path.Combine(esde, "settings", "es_settings.xml"), "<?xml version=\"1.0\"?>\n<string name=\"ROMDirectory\" value=\"\" />\n");
            Touch(Path.Combine(roms, "psx", "Cool Game (USA).chd"));
            Touch(Path.Combine(roms, "psx", "Plain Game (USA).chd"));
            Touch(Path.Combine(roms, "psxhacks", "Hack (USA).chd"));
            // As ES-DE writes it: two root elements, relative paths, its date format.
            Touch(Path.Combine(esde, "gamelists", "psx", "gamelist.xml"), @"<?xml version=""1.0""?>
<alternativeEmulator>
	<label>DuckStation (Standalone)</label>
</alternativeEmulator>
<gameList>
	<game>
		<path>./Cool Game (USA).chd</path>
		<name>Cool Game: Director's Cut</name>
		<desc>A cool game.</desc>
		<rating>0.8</rating>
		<releasedate>19990923T000000</releasedate>
		<developer>Cool Studio</developer>
		<publisher>Big Publisher</publisher>
		<genre>Action / Platform</genre>
		<favorite>true</favorite>
		<completed>true</completed>
		<playcount>3</playcount>
		<playtime>5400</playtime>
		<lastplayed>20261221T142553</lastplayed>
		<altemulator>SwanStation</altemulator>
	</game>
	<game>
		<path>./Plain Game (USA).chd</path>
		<name>Plain Game (USA)</name>
		<playcount>1</playcount>
		<playtime>53</playtime>
	</game>
</gameList>
");
            Touch(Path.Combine(esde, "collections", "custom-Couch Co-op.cfg"), "%ROMPATH%/psx/Plain Game (USA).chd\n");
            Touch(Path.Combine(esde, "custom_systems", "es_systems.xml"), @"<?xml version=""1.0""?>
<systemList>
	<system>
		<name>psxhacks</name>
		<fullname>PlayStation Hacks</fullname>
		<path>%ROMPATH%/psxhacks</path>
		<platform>psx</platform>
	</system>
</systemList>
");

            var systems = EsDe.ListSystems(esde, roms);
            Assert.AreEqual("sony_playstation", systems.Single(a => a.Name == "psxhacks").PlatformId, "a custom system takes the platform it declares");

            using var db = new GameDatabase(Path.Combine(temp.TempPath, "db"));
            db.OpenDatabase();
            var duck = LinuxEmulators.CreateEmulator(new DetectedEmulator
            {
                DefinitionId = "duckstation", Name = "DuckStation", Executable = "/usr/bin/duckstation-qt",
                Profiles = { new DetectedEmulatorProfile { Name = "Default", Arguments = "\"{ImagePath}\"", Platforms = { "sony_playstation" }, ImageExtensions = { "chd" } } }
            }, db);
            var retroarch = LinuxEmulators.CreateEmulator(new DetectedEmulator
            {
                DefinitionId = "retroarch", Name = "RetroArch", Executable = "/usr/bin/retroarch",
                Profiles = { new DetectedEmulatorProfile { Name = "SwanStation", Arguments = "-f -L swan.so \"{ImagePath}\"", Platforms = { "sony_playstation" }, ImageExtensions = { "chd" } } }
            }, db);
            db.Emulators.Add(duck);
            db.Emulators.Add(retroarch);
            var config = new GameScannerConfig
            {
                Name = "psx", Directory = Path.Combine(roms, "psx"), EmulatorId = duck.Id, EmulatorProfileId = duck.CustomProfiles[0].Id,
                MergeRelatedFiles = true, ScanSubfolders = true, InGlobalUpdate = true
            };

            var scanned = EmulatedImport.Scan(new[] { config }, db, CancellationToken.None, out var platforms, out var regions);
            EmulatedImport.Import(scanned, platforms, regions, db, esde, roms);
            var cool = db.Games.Single(a => a.Name == "Cool Game: Director's Cut");
            Assert.AreEqual("A cool game.", cool.Description);
            Assert.AreEqual(80, cool.CommunityScore);
            Assert.AreEqual(1999, cool.ReleaseDate?.Year);
            Assert.AreEqual("Cool Studio", db.Companies[cool.DeveloperIds.Single()].Name);
            Assert.AreEqual("Big Publisher", db.Companies[cool.PublisherIds.Single()].Name);
            CollectionAssert.AreEquivalent(new[] { "Action", "Platform" }, cool.GenreIds.Select(a => db.Genres[a].Name));
            Assert.IsTrue(cool.Favorite);
            Assert.AreEqual("Completed", db.CompletionStatuses[cool.CompletionStatusId].Name);
            Assert.AreEqual(5400UL, cool.Playtime);
            Assert.AreEqual(3UL, cool.PlayCount);
            Assert.AreEqual(new DateTime(2026, 12, 21, 14, 25, 53), cool.LastActivity);
            Assert.AreEqual(retroarch.CustomProfiles[0].Id, cool.GameActions.Single().EmulatorProfileId, "the emulator picked for this game in ES-DE");

            var plain = db.Games.Single(a => a.Name == "Plain Game");
            Assert.AreEqual("Plain Game", plain.Name, "an unscraped ES-DE name (the file name) doesn't replace the cleaned one");
            Assert.AreEqual(53UL, plain.Playtime);
            Assert.AreEqual("Couch Co-op", db.Categories[plain.CategoryIds.Single()].Name, "ES-DE collections become categories");
            Assert.AreEqual(duck.CustomProfiles[0].Id, plain.GameActions.Single().EmulatorProfileId);

            // Played more in ES-DE, renamed in Playnite: the next update takes the time, keeps the name.
            plain.Name = "My Name";
            plain.Playtime = 20;
            db.Games.Update(plain);
            File.WriteAllText(Path.Combine(esde, "gamelists", "psx", "gamelist.xml"),
                File.ReadAllText(Path.Combine(esde, "gamelists", "psx", "gamelist.xml")).Replace("<playtime>53</playtime>", "<playtime>600</playtime>"));
            db.GameScanners.Add(config);
            EmulatedImport.UpdateAll(db, CancellationToken.None, home: home);
            plain = db.Games[plain.Id];
            Assert.AreEqual(600UL, plain.Playtime);
            Assert.AreEqual("My Name", plain.Name);
            Assert.AreEqual(5400UL, db.Games[cool.Id].Playtime, "time played isn't added twice");
        }

        [Test]
        public void EsDeEmulatorLabelsMatchTheRightCore()
        {
            using var temp = TempDirectory.Create();
            using var db = new GameDatabase(Path.Combine(temp.TempPath, "db"));
            db.OpenDatabase();
            var retroarch = LinuxEmulators.CreateEmulator(new DetectedEmulator
            {
                DefinitionId = "retroarch", Name = "RetroArch", Executable = "/usr/bin/retroarch",
                Profiles =
                {
                    new DetectedEmulatorProfile { Name = "Snes9x", Platforms = { "nintendo_super_nes" } },
                    new DetectedEmulatorProfile { Name = "Snes9x 2010", Platforms = { "nintendo_super_nes" } },
                    new DetectedEmulatorProfile { Name = "PCSX2", Platforms = { "sony_playstation2" } },
                }
            }, db);
            var candidates = retroarch.CustomProfiles.Select(p => (retroarch, p)).ToList();
            Assert.AreEqual("Snes9x 2010", EsDe.MatchLabel("Snes9x 2010", candidates).Profile.Name);
            Assert.AreEqual("Snes9x", EsDe.MatchLabel("Snes9x - Current", candidates).Profile.Name);
            Assert.AreEqual("PCSX2", EsDe.MatchLabel("LRPS2", candidates).Profile.Name, "ES-DE's name for the libretro PCSX2 core");
            Assert.IsNull(EsDe.MatchLabel("Mesen", candidates).Profile);
        }
    }
}
