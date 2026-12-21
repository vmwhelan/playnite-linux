using CommunityToolkit.Mvvm.ComponentModel;
using Playnite.Database;
using Playnite.SDK.Models;
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;

using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace Playnite.UI.ViewModels
{
    /// <summary>
    /// Edits the basics of one game: names, install state and folder, the program
    /// it runs, and its cover and background. Changes are written on Save only.
    /// </summary>
    public partial class EditGameViewModel : ObservableObject
    {
        private readonly GameDatabase database;
        private readonly Guid gameId;
        private readonly bool originalInstalled;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanSave))]
        private string name;

        [ObservableProperty]
        private string sortingName;

        [ObservableProperty]
        private bool isInstalled;

        [ObservableProperty]
        private string installDirectory;

        [ObservableProperty]
        private string actionPath;

        [ObservableProperty]
        private string actionArguments;

        [ObservableProperty]
        private string actionWorkingDir;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CoverText))]
        private string newCoverPath;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(BackgroundText))]
        private string newBackgroundPath;

        public bool CanSave => !Name.IsNullOrWhiteSpace();

        /// <summary>Set for games imported from Steam or Lutris.</summary>
        public string LibraryName { get; }
        public bool IsLibraryGame => LibraryName != null;

        /// <summary>A play action this editor can't edit (URL, script, emulator), shown read-only.</summary>
        public string OtherPlayAction { get; }
        public bool HasOtherPlayAction => OtherPlayAction != null;
        public bool CanEditAction => OtherPlayAction == null;

        private readonly string currentCoverText;
        private readonly string currentBackgroundText;
        public string CoverText => NewCoverPath ?? currentCoverText;
        public string BackgroundText => NewBackgroundPath ?? currentBackgroundText;

        public EditGameViewModel(Game game, GameDatabase database, string libraryName)
        {
            this.database = database;
            gameId = game.Id;
            LibraryName = game.PluginId == Guid.Empty ? null : (libraryName ?? "another library");
            name = game.Name;
            sortingName = game.SortingName;
            isInstalled = originalInstalled = game.IsInstalled;
            installDirectory = game.InstallDirectory;

            var action = game.GameActions?.FirstOrDefault(a => a.IsPlayAction);
            if (action?.Type == GameActionType.File || action == null)
            {
                actionPath = action?.Path;
                actionArguments = action?.Arguments;
                actionWorkingDir = action?.WorkingDir;
            }
            else
            {
                OtherPlayAction = $"{action.Type}: {action.Path}".Trim();
            }

            currentCoverText = game.CoverImage.IsNullOrEmpty() ? "None" : "Current image";
            currentBackgroundText = game.BackgroundImage.IsNullOrEmpty() ? "None" : "Current image";
        }

        public void Save()
        {
            var game = database.Games[gameId] ?? throw new InvalidOperationException("The game was removed.");
            game.Name = Name.Trim();
            game.SortingName = SortingName.IsNullOrWhiteSpace() ? null : SortingName.Trim();
            game.InstallDirectory = InstallDirectory.IsNullOrWhiteSpace() ? null : InstallDirectory.Trim();
            if (IsInstalled != originalInstalled)
            {
                game.IsInstalled = IsInstalled;
                // Keeps library updates from flipping a deliberate change back.
                if (IsLibraryGame)
                {
                    game.OverrideInstallState = true;
                }
            }

            if (CanEditAction)
            {
                SaveAction(game);
            }

            string oldCover = null, oldBackground = null;
            if (!NewCoverPath.IsNullOrEmpty())
            {
                oldCover = game.CoverImage;
                game.CoverImage = database.AddFile(NewCoverPath, game.Id, true, CancellationToken.None);
            }

            if (!NewBackgroundPath.IsNullOrEmpty())
            {
                oldBackground = game.BackgroundImage;
                game.BackgroundImage = database.AddFile(NewBackgroundPath, game.Id, true, CancellationToken.None);
            }

            database.Games.Update(game);
            if (!oldCover.IsNullOrEmpty() && oldCover != game.CoverImage)
            {
                database.RemoveFile(oldCover);
            }

            if (!oldBackground.IsNullOrEmpty() && oldBackground != game.BackgroundImage)
            {
                database.RemoveFile(oldBackground);
            }
        }

        private void SaveAction(Game game)
        {
            var existing = game.GameActions?.FirstOrDefault(a => a.IsPlayAction && a.Type == GameActionType.File);
            if (ActionPath.IsNullOrWhiteSpace())
            {
                // No program: a library game falls back to its launcher (Steam, Lutris).
                if (existing != null)
                {
                    game.GameActions.Remove(existing);
                }

                return;
            }

            if (existing == null)
            {
                existing = new GameAction { Name = "Play", IsPlayAction = true, Type = GameActionType.File };
                game.GameActions ??= new ObservableCollection<GameAction>();
                game.GameActions.Insert(0, existing);
            }

            existing.Path = ActionPath.Trim();
            existing.Arguments = ActionArguments.IsNullOrWhiteSpace() ? null : ActionArguments.Trim();
            existing.WorkingDir = ActionWorkingDir.IsNullOrWhiteSpace()
                ? (Path.IsPathRooted(existing.Path) ? Path.GetDirectoryName(existing.Path) : null)
                : ActionWorkingDir.Trim();
        }
    }
}
