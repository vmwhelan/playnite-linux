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
        private readonly ConcurrentDictionary<Guid, PlayController> running = new();

        /// <summary>Add-ons' ways to start a game that has no play action of its own (their play controllers).</summary>
        public Func<Game, System.Collections.Generic.List<PlayController>> AddonPlayActions { get; set; }

        /// <summary>Before a game starts (add-ons' OnGameStarting); false calls the start off.</summary>
        public Func<Game, GameAction, bool> Starting { get; set; }

        /// <summary>Raised on the UI thread when starting a game fails: (game, error message).</summary>
        public event Action<Game, string> StartFailed;
        public event Action<Game> GameStarted;

        /// <summary>A start is under way (before the game's process shows up).</summary>
        public event Action<Game> Launching;
        public event Action<Game, ulong> GameStopped;

        private readonly ConcurrentDictionary<Guid, bool> preparing = new();
        /// <summary>Where results of background work (pre-start scripts) are handled: the UI thread.</summary>
        public System.Threading.SynchronizationContext UiContext { get; set; }

        public GameLauncher(GameDatabase database, LibraryImporter libraries)
        {
            this.database = database;
            this.libraries = libraries;
            UiContext = System.Threading.SynchronizationContext.Current;
        }

        /// <summary>The app's global game scripts (Settings › Scripts); null for none.</summary>
        public Func<PlayniteSettings> Settings { get; set; }

        public enum ScriptStage
        {
            BeforeStart,
            Started,
            Exited
        }

        /// <summary>
        /// Upstream's game scripts for one stage, in upstream's order: the global script (unless
        /// the game opts out), then the game's own. They run with bash here.
        /// </summary>
        public System.Collections.Generic.List<string> GetScripts(Game game, ScriptStage stage)
        {
            var settings = Settings?.Invoke();
            var (global, useGlobal, own) = stage switch
            {
                ScriptStage.BeforeStart => (settings?.PreScript, game.UseGlobalPreScript, game.PreScript),
                ScriptStage.Started => (settings?.GameStartedScript, game.UseGlobalGameStartedScript, game.GameStartedScript),
                _ => (settings?.PostScript, game.UseGlobalPostScript, game.PostScript)
            };
            var scripts = new System.Collections.Generic.List<string>();
            if (useGlobal && !string.IsNullOrWhiteSpace(global))
            {
                scripts.Add(global);
            }

            if (!string.IsNullOrWhiteSpace(own))
            {
                scripts.Add(own);
            }

            return scripts;
        }

        /// <summary>Runs a stage's scripts; throws (stopping a start) if a script fails.</summary>
        private void RunScripts(Game game, ScriptStage stage)
        {
            foreach (var script in GetScripts(game, stage))
            {
                using var runtime = new ShellScriptRuntime($"{game.Name} {stage} script");
                runtime.Execute(script, game.IsInstalled && System.IO.Directory.Exists(game.InstallDirectory) ? game.InstallDirectory : null,
                    new System.Collections.Generic.Dictionary<string, object> { { "Game", game } });
            }
        }

        private void RunScriptsInBackground(Game game, ScriptStage stage)
        {
            if (GetScripts(game, stage).Count == 0)
            {
                return;
            }

            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    RunScripts(game, stage);
                }
                catch (Exception e)
                {
                    logger.Warn($"{stage} script of {game.Name} failed: {e.Message}");
                }
            });
        }

        private void Post(Action action)
        {
            if (UiContext == null)
            {
                action();
            }
            else
            {
                UiContext.Post(_ => action(), null);
            }
        }

        public bool IsRunning(Guid gameId) => running.ContainsKey(gameId);

        /// <summary>Games launching or running (tracked) right now.</summary>
        public int ActiveCount => running.Count;

        public void Play(Game game, GameAction chosenAction = null)
        {
            if (game == null || running.ContainsKey(game.Id) || preparing.ContainsKey(game.Id))
            {
                return;
            }

            // Scripts that run before the game: off the UI thread, and a failing one stops the start.
            if (GetScripts(game, ScriptStage.BeforeStart).Count > 0)
            {
                preparing[game.Id] = true;
                UpdateGame(game.Id, g => g.IsLaunching = true);
                System.Threading.Tasks.Task.Run(() =>
                {
                    string error = null;
                    try
                    {
                        RunScripts(game, ScriptStage.BeforeStart);
                    }
                    catch (Exception e)
                    {
                        error = e.Message;
                    }

                    Post(() =>
                    {
                        preparing.TryRemove(game.Id, out _);
                        UpdateGame(game.Id, g => g.IsLaunching = false);
                        if (error != null)
                        {
                            logger.Warn($"Pre-script of {game.Name} failed: {error}");
                            Fail(game, $"its script that runs before starting failed: {error}");
                        }
                        else
                        {
                            Start(database.Games[game.Id] ?? game, chosenAction);
                        }
                    });
                });
                return;
            }

            Start(game, chosenAction);
        }

        private void Start(Game game, GameAction chosenAction)
        {
            var action = chosenAction ?? game.GameActions?.FirstOrDefault(a => a.IsPlayAction);
            var libraryController = action == null ? libraries?.GetPlayController(game) : null;
            PlayController addonController = null;
            if (action == null && libraryController == null)
            {
                try
                {
                    addonController = AddonPlayActions?.Invoke(game)?.FirstOrDefault();
                }
                catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
                {
                    logger.Error(e, $"An add-on failed to give a way to start {game.Name}");
                    Fail(game, $"its add-on failed: {e.Message}");
                    return;
                }
            }

            if (action == null && libraryController == null && addonController == null)
            {
                Fail(game, game.IsInstalled || game.PluginId == Guid.Empty
                    ? ResourceProvider.GetString(LOC.ErrorNoPlayAction)
                    : "it isn't installed.");
                return;
            }

            if (Starting?.Invoke(game, action) == false)
            {
                logger.Info($"An add-on called off starting {game.Name}");
                addonController?.Dispose();
                return;
            }

            Launching?.Invoke(game);
            if (addonController != null)
            {
                StartAddon(game, addonController);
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

        private void StartAddon(Game game, PlayController controller)
        {
            controller.Started += (_, _) => OnStarted(game);
            controller.Stopped += (_, args) => OnStopped(game, controller, args);
            running[game.Id] = controller;
            UpdateGame(game.Id, g => g.IsLaunching = true);
            try
            {
                logger.Info($"Starting {game.Name} through its add-on ({controller.Name ?? controller.GetType().Name})");
                controller.Play(new PlayActionArgs());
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
            RunScriptsInBackground(game, ScriptStage.Started);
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

        private void OnStopped(Game game, PlayController controller, GameStoppedEventArgs args)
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
            RunScriptsInBackground(game, ScriptStage.Exited);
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
