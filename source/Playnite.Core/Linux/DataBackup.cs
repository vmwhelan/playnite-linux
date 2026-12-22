using Playnite.Database;
using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Playnite.Linux
{
    /// <summary>A backup or restore to run the next time Playnite starts, before the library is opened (as upstream does).</summary>
    public class PendingDataAction
    {
        public BackupOptions Backup { get; set; }
        public BackupRestoreOptions Restore { get; set; }
        /// <summary>A scheduled backup (Settings › Backup): updates the last backup time when done.</summary>
        public bool IsAutomatic { get; set; }
        /// <summary>Start in fullscreen afterwards (it was running in fullscreen).</summary>
        public bool Fullscreen { get; set; }
    }

    /// <summary>
    /// Upstream's Backup Data / Restore Data Backup on top of its own <see cref="Playnite.Backup"/> (same zip layout):
    /// the library can only be copied while it's closed, so the running Playnite hands the job to a new start
    /// and exits; the new start does it, then carries on normally.
    /// </summary>
    public static class DataBackup
    {
        private static readonly JsonSerializerOptions json = new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

        /// <summary>Where backups go unless chosen otherwise: ~/Documents/Playnite Backups (or ~/Playnite Backups).</summary>
        public static string DefaultFolder
        {
            get
            {
                var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                return Path.Combine(string.IsNullOrEmpty(documents) ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : documents, "Playnite Backups");
            }
        }

        public static string DefaultFileName(DateTime? now = null) => $"PlayniteBackup-{(now ?? DateTime.Now):yyyy-MM-dd-HH-mm-ss}.zip";

        /// <summary>Back Up Data…: settings and library always, game media (covers, backgrounds, icons) optionally.</summary>
        public static BackupOptions ManualOptions(string dataDir, string libraryDir, string outputFile, bool includeMedia)
        {
            var items = new List<BackupDataItem> { BackupDataItem.Settings, BackupDataItem.Library, BackupDataItem.ExtensionsData };
            if (includeMedia)
            {
                items.Add(BackupDataItem.LibraryFiles);
            }

            return new BackupOptions
            {
                DataDir = dataDir,
                LibraryDir = libraryDir,
                OutputFile = outputFile,
                BackupItems = items,
                // Upstream's rotation also runs after a manual backup and would delete scheduled backups in the same folder.
                RotatingBackups = 100000
            };
        }

        /// <summary>The scheduled backup's options (Settings › Backup), into the default folder when none is set.</summary>
        public static BackupOptions AutomaticOptions(PlayniteSettings settings, string dataDir, string libraryDir)
        {
            var options = Playnite.Backup.GetAutoBackupOptions(settings, dataDir, libraryDir);
            if (string.IsNullOrWhiteSpace(options.OutputDir))
            {
                options.OutputDir = DefaultFolder;
            }

            return options;
        }

        /// <summary>What a backup file holds (only what's really in it, unlike upstream's list).</summary>
        public static List<BackupDataItem> Contents(string backupFile)
        {
            var result = new List<BackupDataItem>();
            using var archive = ZipFile.OpenRead(backupFile);
            var names = archive.Entries.Select(a => a.FullName.Replace('\\', '/')).ToList();
            bool Under(string root) => names.Any(a => a.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase));
            if (names.Any(a => a.Equals(PlaynitePaths.ConfigFileName, StringComparison.OrdinalIgnoreCase)))
            {
                result.Add(BackupDataItem.Settings);
            }

            if (Under("library"))
            {
                result.Add(BackupDataItem.Library);
            }

            if (Under("libraryfiles"))
            {
                result.Add(BackupDataItem.LibraryFiles);
            }

            if (Under("extensiondata"))
            {
                result.Add(BackupDataItem.ExtensionsData);
            }

            if (Under("extension"))
            {
                result.Add(BackupDataItem.Extensions);
            }

            if (Under("themes"))
            {
                result.Add(BackupDataItem.Themes);
            }

            return result;
        }

        /// <summary>
        /// Restores a backup, after first backing up what's there now (into <paramref name="safetyFolder"/>, by default
        /// the data folder's Backup folder) so a restore can be undone. Returns that safety backup's path.
        /// </summary>
        public static string Restore(BackupRestoreOptions options, string safetyFolder = null)
        {
            List<BackupDataItem> contents;
            try
            {
                contents = Contents(options.BackupFile);
            }
            catch (InvalidDataException)
            {
                contents = new List<BackupDataItem>(); // not a zip file at all
            }

            if (contents.Count == 0)
            {
                throw new InvalidDataException($"{Path.GetFileName(options.BackupFile)} isn't a Playnite backup.");
            }

            safetyFolder ??= Path.Combine(options.DataDir, "Backup");
            Directory.CreateDirectory(safetyFolder);
            var safety = Path.Combine(safetyFolder, $"before-restore-{DateTime.Now:yyyy-MM-dd-HH-mm-ss}.zip");
            Playnite.Backup.BackupData(ManualOptions(options.DataDir, options.LibraryDir, safety, options.RestoreItems?.Contains(BackupDataItem.LibraryFiles) == true),
                System.Threading.CancellationToken.None);
            Playnite.Backup.RestoreBackup(options);
            return safety;
        }

        public static string ActionFile => PlaynitePaths.BackupActionFile;

        public static void SaveAction(PendingDataAction action, string path = null) =>
            File.WriteAllText(path ?? ActionFile, JsonSerializer.Serialize(action, json));

        /// <summary>The pending action, or null; the file is removed once read, so it never runs twice.</summary>
        public static PendingDataAction TakeAction(string path = null)
        {
            path ??= ActionFile;
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                return JsonSerializer.Deserialize<PendingDataAction>(File.ReadAllText(path), json);
            }
            catch (Exception e)
            {
                LogManager.GetLogger().Error(e, "Couldn't read the pending backup action.");
                return null;
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
