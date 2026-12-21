using Avalonia.Threading;
using Playnite.Database;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.UI.ViewModels;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Playnite.UI.Services
{
    /// <summary>
    /// Mirrors the game database as view models and keeps them in sync with
    /// database events, which can arrive on any thread.
    /// </summary>
    public class LibraryService
    {
        private readonly Dictionary<Guid, GameViewModel> byId = new();

        public GameDatabase Database { get; }
        public ObservableCollection<GameViewModel> Games { get; } = new();

        /// <summary>Raised on the UI thread after games are added, removed or updated.</summary>
        public event EventHandler LibraryChanged;

        public LibraryService(GameDatabase database)
        {
            Database = database;
            foreach (var game in database.Games)
            {
                Add(game);
            }

            database.Games.ItemCollectionChanged += (_, args) => Dispatcher.UIThread.Post(() =>
            {
                foreach (var game in args.RemovedItems)
                {
                    if (byId.Remove(game.Id, out var vm))
                    {
                        Games.Remove(vm);
                    }
                }

                foreach (var game in args.AddedItems)
                {
                    Add(game);
                }

                LibraryChanged?.Invoke(this, EventArgs.Empty);
            });

            database.Games.ItemUpdated += (_, args) => Dispatcher.UIThread.Post(() =>
            {
                foreach (var update in args.UpdatedItems)
                {
                    if (byId.TryGetValue(update.NewData.Id, out var vm))
                    {
                        vm.Update(update.NewData);
                    }
                }

                LibraryChanged?.Invoke(this, EventArgs.Empty);
            });
        }

        private void Add(Game game)
        {
            if (game.Hidden || byId.ContainsKey(game.Id))
            {
                return;
            }

            var vm = new GameViewModel(game, Database);
            byId[game.Id] = vm;
            Games.Add(vm);
        }
    }
}
