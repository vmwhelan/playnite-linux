using NUnit.Framework;
using Playnite.Common;
using Playnite.Database;
using Playnite.Linux;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Playnite.Tests.Linux
{
    [TestFixture]
    public class DataBackupTests
    {
        private static (string Data, string Library) MakeData(string root, string gameName, string configText)
        {
            var data = Path.Combine(root, "data");
            var library = Path.Combine(data, "library");
            Directory.CreateDirectory(data);
            File.WriteAllText(Path.Combine(data, "config.json"), configText);
            using (var db = new GameDatabase(library))
            {
                db.OpenDatabase();
                var game = new Game(gameName);
                db.Games.Add(game);
                var cover = Path.Combine(root, "cover.png");
                File.WriteAllText(cover, "png " + gameName);
                game.CoverImage = db.AddFile(cover, game.Id, true, CancellationToken.None);
                db.Games.Update(game);
            }

            return (data, library);
        }

        [Test]
        public void BackupAndRestoreRoundTrip()
        {
            using var temp = TempDirectory.Create();
            var (data, library) = MakeData(Path.Combine(temp.TempPath, "a"), "Original Game", "{ \"Theme\": \"old\" }");
            var zip = Path.Combine(temp.TempPath, "backups", DataBackup.DefaultFileName(new DateTime(2026, 12, 21, 10, 0, 0)));
            Playnite.Backup.BackupData(DataBackup.ManualOptions(data, library, zip, includeMedia: true), CancellationToken.None);
            CollectionAssert.IsSubsetOf(new[] { BackupDataItem.Settings, BackupDataItem.Library, BackupDataItem.LibraryFiles }, DataBackup.Contents(zip));

            // Things change after the backup...
            File.WriteAllText(Path.Combine(data, "config.json"), "{ \"Theme\": \"new\" }");
            using (var db = new GameDatabase(library))
            {
                db.OpenDatabase();
                db.Games.Remove(db.Games.Single().Id);
                db.Games.Add(new Game("Added Later"));
            }

            // ...and the restore brings back the backup, keeping a copy of what was there.
            var safety = DataBackup.Restore(new BackupRestoreOptions
            {
                BackupFile = zip, DataDir = data, LibraryDir = library,
                RestoreItems = new List<BackupDataItem> { BackupDataItem.Settings, BackupDataItem.Library, BackupDataItem.LibraryFiles }
            });
            StringAssert.Contains("old", File.ReadAllText(Path.Combine(data, "config.json")));
            using (var db = new GameDatabase(library))
            {
                db.OpenDatabase();
                var game = db.Games.Single();
                Assert.AreEqual("Original Game", game.Name);
                Assert.AreEqual("png Original Game", File.ReadAllText(db.GetFullFilePath(game.CoverImage)));
            }

            Assert.IsTrue(File.Exists(safety), "the state before the restore is kept");
            StringAssert.StartsWith(Path.Combine(data, "Backup"), safety);
            CollectionAssert.Contains(DataBackup.Contents(safety), BackupDataItem.Library);
        }

        [Test]
        public void SettingsOnlyRestoreLeavesTheLibraryAlone()
        {
            using var temp = TempDirectory.Create();
            var (data, library) = MakeData(Path.Combine(temp.TempPath, "a"), "Kept Game", "{ \"Theme\": \"old\" }");
            var zip = Path.Combine(temp.TempPath, "b.zip");
            Playnite.Backup.BackupData(DataBackup.ManualOptions(data, library, zip, includeMedia: false), CancellationToken.None);
            CollectionAssert.DoesNotContain(DataBackup.Contents(zip), BackupDataItem.LibraryFiles, "media only when asked");

            using (var db = new GameDatabase(library))
            {
                db.OpenDatabase();
                db.Games.Add(new Game("Added Later"));
            }

            DataBackup.Restore(new BackupRestoreOptions
            {
                BackupFile = zip, DataDir = data, LibraryDir = library, RestoreItems = new List<BackupDataItem> { BackupDataItem.Settings }
            });
            using (var db = new GameDatabase(library))
            {
                db.OpenDatabase();
                Assert.AreEqual(2, db.Games.Count);
            }
        }

        [Test]
        public void ManualBackupsKeepOtherBackupsAndScheduledOnesRotate()
        {
            using var temp = TempDirectory.Create();
            var (data, library) = MakeData(Path.Combine(temp.TempPath, "a"), "Game", "{}");
            var folder = Path.Combine(temp.TempPath, "backups");
            Directory.CreateDirectory(folder);
            foreach (var day in new[] { 1, 2, 3 })
            {
                File.WriteAllText(Path.Combine(folder, DataBackup.DefaultFileName(new DateTime(2026, 12, day))), "old");
            }

            Playnite.Backup.BackupData(DataBackup.ManualOptions(data, library, Path.Combine(folder, DataBackup.DefaultFileName()), false), CancellationToken.None);
            Assert.AreEqual(4, Directory.GetFiles(folder).Length, "a manual backup deletes nothing");

            var settings = new PlayniteSettings { AutoBackupDir = folder, RotatingBackups = 1 };
            Playnite.Backup.BackupData(DataBackup.AutomaticOptions(settings, data, library), CancellationToken.None);
            Assert.AreEqual(2, Directory.GetFiles(folder).Length, "scheduled backups keep the newest plus the number to keep");
        }

        [Test]
        public void PendingActionRunsOnce()
        {
            using var temp = TempDirectory.Create();
            var file = Path.Combine(temp.TempPath, "backup.json");
            DataBackup.SaveAction(new PendingDataAction { Backup = DataBackup.ManualOptions("/d", "/d/library", "/b/x.zip", true), Fullscreen = true }, file);
            var action = DataBackup.TakeAction(file);
            Assert.AreEqual("/b/x.zip", action.Backup.OutputFile);
            CollectionAssert.Contains(action.Backup.BackupItems, BackupDataItem.LibraryFiles);
            Assert.IsTrue(action.Fullscreen);
            Assert.IsNull(DataBackup.TakeAction(file));
        }

        [Test]
        public void ANonBackupZipIsRefused()
        {
            using var temp = TempDirectory.Create();
            var zip = Path.Combine(temp.TempPath, "other.zip");
            using (var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
            {
                archive.CreateEntry("readme.txt");
            }

            CollectionAssert.IsEmpty(DataBackup.Contents(zip));
            Assert.Throws<InvalidDataException>(() => DataBackup.Restore(new BackupRestoreOptions
            {
                BackupFile = zip, DataDir = Path.Combine(temp.TempPath, "d"), LibraryDir = Path.Combine(temp.TempPath, "d", "library"),
                RestoreItems = new List<BackupDataItem> { BackupDataItem.Library }
            }));
        }
    }
}
