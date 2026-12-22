using CommunityToolkit.Mvvm.ComponentModel;
using Playnite.Linux;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace Playnite.UI.ViewModels
{
    /// <summary>The window shown while a backup or restore runs at startup, before the library is opened.</summary>
    public partial class DataActionViewModel : ObservableObject
    {
        private readonly CancellationTokenSource cancel = new();

        public DataActionViewModel(PendingDataAction action)
        {
            Action = action;
            status = action.Restore != null
                ? $"Restoring from {Path.GetFileName(action.Restore.BackupFile)}…"
                : action.IsAutomatic ? "Making the scheduled backup…" : "Saving the backup…";
        }

        public PendingDataAction Action { get; }

        public string Title => Action.Restore != null ? "Restoring Playnite data" : "Backing up Playnite data";

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanCancel))]
        private bool isWorking = true;

        [ObservableProperty]
        private bool failed;

        [ObservableProperty]
        private string status;

        public bool CanCancel => IsWorking && Action.Backup != null;

        /// <summary>What to show in the main window afterwards.</summary>
        public string ResultMessage { get; private set; }

        public void Cancel() => cancel.Cancel();

        /// <summary>Runs the backup or restore; true when it worked (or a backup was cancelled), false when it failed.</summary>
        public async Task<bool> Run()
        {
            try
            {
                await Task.Run(() =>
                {
                    if (Action.Restore != null)
                    {
                        var safety = DataBackup.Restore(Action.Restore);
                        ResultMessage = $"Restored from {Path.GetFileName(Action.Restore.BackupFile)}. What was there before is saved in {safety}.";
                    }
                    else if (Action.Backup != null)
                    {
                        Playnite.Backup.BackupData(Action.Backup, cancel.Token);
                        ResultMessage = cancel.IsCancellationRequested ? "Backup cancelled." : $"Backup saved to {Action.Backup.OutputFile}.";
                    }
                });
                return true;
            }
            catch (Exception e)
            {
                Playnite.SDK.LogManager.GetLogger().Error(e, Action.Restore != null ? "Restore failed." : "Backup failed.");
                Status = (Action.Restore != null ? "The restore failed: " : "The backup failed: ") + e.Message;
                ResultMessage = Status;
                Failed = true;
                return false;
            }
            finally
            {
                IsWorking = false;
            }
        }
    }
}
