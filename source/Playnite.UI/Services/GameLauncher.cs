using Playnite.Controllers;
using Playnite.Database;
using Playnite.Libraries;
using Playnite.Scripting;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Concurrent;
using System.Linq;

namespace Playnite.UI.Services
{
    /// <summary>
    /// Starts games and keeps their state (running, play time, last played) in the
    /// database. A trimmed-down version of upstream's GamesEditor play logic:
    /// the game's own play action (file, URL, script, emulator) if it has one,
    /// otherwise the play controller of the built-in library it came from.
    /// </summary>
    public class GameLauncher
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private readonly GameDatabase database;
        private readonly LibraryImporter libraries;
        private readonly ConcurrentDictionary<Guid, GenericPlayController> running = new();

        /// <summary>Raised on the UI thread when starting a game fails: (game, error message).</summary>
        public event Action<Game, string> StartFailed;
        public event Action<Game> GameStarted;
        public event Action<Game, ulong> GameStopped;

        public GameLauncher(GameDatabase database, LibraryImporter libraries)
        {
            this.database = database;
            this.libraries = libraries;
        }

        public bool IsRunning(Guid gameId) => running.ContainsKey(gameId);

        /// <summary>Games launching or running (tracked) right now.</summary>
        public int ActiveCount => running.Count;

        public void Play(Game game)
        {
            if (game == null || running.ContainsKey(game.Id))
            {
                return;
            }

            var action = game.GameActions?.FirstOrDefault(a => a.IsPlayAction);
            var libraryController = action == null ? libraries?.GetPlayController(game) : null;
            if (action == null && libraryController == null)
            {
                Fail(game, game.IsInstalled || game.PluginId == Guid.Empty
                    ? ResourceProvider.GetString(LOC.ErrorNoPlayAction)
                    : "it isn't installed.");
                return;
            }

            var controller = new GenericPlayController(database, game, new ShellScriptRuntime($"{game.Name} scripts"), null);
            controller.Started += (_, _) => OnStarted(game);
            controller.Stopped += (_, args) => OnStopped(game, controller, args);
            running[game.Id] = controller;
            UpdateGame(game.Id, g => g.IsLaunching = true);

            try
            {
                var startingArgs = new OnGameStartingEventArgs { Game = game, SourceAction = action };
                if (libraryController != null)
                {
                    controller.Start(libraryController);
                }
                else if (action.Type == GameActionType.Emulator)
                {
                    controller.StartEmulator(CreateEmulationAction(game, action), true, startingArgs);
                }
                else
                {
                    controller.Start(action, true, startingArgs);
                }
            }
            catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
            {
                logger.Error(e, $"Failed to start {game.Name}");
                running.TryRemove(game.Id, out _);
                controller.Dispose();
                UpdateGame(game.Id, g => { g.IsLaunching = false; g.IsRunning = false; });
                Fail(game, e.Message);
            }
        }

        private EmulationPlayAction CreateEmulationAction(Game game, GameAction action)
        {
            var emulator = database.Emulators[action.EmulatorId] ?? throw new Exception("Emulator not found.");
            var profile = action.EmulatorProfileId == null
                ? game.GetCompatibleProfiles(emulator).FirstOrDefault()
                : emulator.GetProfile(action.EmulatorProfileId);
            if (profile == null)
            {
                throw new Exception($"No usable profile in emulator {emulator.Name}.");
            }

            var emuAction = action.GetClone<GameAction, EmulationPlayAction>();
            emuAction.SelectedEmulatorProfile = profile;
            emuAction.SelectedRomPath = game.Roms?.FirstOrDefault()?.Path;
            return emuAction;
        }

        private void OnStarted(Game game)
        {
            logger.Info($"Started {game.Name}");
            UpdateGame(game.Id, g =>
            {
                g.IsLaunching = false;
                g.IsRunning = true;
                g.LastActivity = DateTime.Now;
                g.PlayCount += 1;
            });
            GameStarted?.Invoke(game);
        }

        /// <summary>
        /// Stops waiting for / tracking a game (the game itself keeps running).
        /// For launches that never start, e.g. when a launcher fails silently.
        /// </summary>
        public void Cancel(Guid gameId)
        {
            if (!running.TryRemove(gameId, out var controller))
            {
                return;
            }

            logger.Info($"Tracking cancelled for {gameId}");
            UpdateGame(gameId, g => { g.IsLaunching = false; g.IsRunning = false; });
            // Dispose can wait a few seconds for a startup script to end.
            System.Threading.Tasks.Task.Run(controller.Dispose);
        }

        private void OnStopped(Game game, GenericPlayController controller, GameStoppedEventArgs args)
        {
            if (!running.TryRemove(game.Id, out _))
            {
                return; // cancelled
            }

            logger.Info($"Stopped {game.Name} after {args.SessionLength} s");
            controller.Dispose();
            UpdateGame(game.Id, g =>
            {
                g.IsLaunching = false;
                g.IsRunning = false;
                g.Playtime += args.SessionLength;
                g.LastActivity = DateTime.Now;
            });
            GameStopped?.Invoke(game, args.SessionLength);
        }

        private void UpdateGame(Guid id, Action<Game> change)
        {
            var dbGame = database.Games[id];
            if (dbGame != null)
            {
                change(dbGame);
                database.Games.Update(dbGame);
            }
        }

        private void Fail(Game game, string message)
        {
            StartFailed?.Invoke(game, message);
        }
    }
}
