using Playnite.Libraries;
using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite.UI.Services
{
    /// <summary>
    /// Upstream's "auto close clients": after a game exits, close its launcher (Steam) once a
    /// grace period passes, unless the session was short or another game has started since.
    /// </summary>
    public class ClientShutdown
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private readonly Func<AutoClientShutdownSettings> settings;
        private readonly Func<Game, LocalLibraryPlugin> getLibrary;
        private readonly Func<int> runningGames;
        private CancellationTokenSource pending;

        /// <summary>Waits the grace period; tests replace it.</summary>
        public Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = Task.Delay;

        public ClientShutdown(Func<AutoClientShutdownSettings> settings, Func<Game, LocalLibraryPlugin> getLibrary, Func<int> runningGames)
        {
            this.settings = settings;
            this.getLibrary = getLibrary;
            this.runningGames = runningGames;
        }

        public void GameStarted()
        {
            pending?.Cancel();
            pending = null;
        }

        /// <summary>Starts the countdown if the settings ask for it. Returns the task for tests.</summary>
        public Task GameStopped(Game game, ulong sessionSeconds)
        {
            var options = settings();
            var library = game == null ? null : getLibrary(game);
            if (options?.ShutdownClients != true || library?.CanShutdownClient != true ||
                options.ShutdownPlugins?.Contains(library.Id) != true || sessionSeconds < options.MinimalSessionTime)
            {
                return Task.CompletedTask;
            }

            pending?.Cancel();
            var cancel = pending = new CancellationTokenSource();
            return CloseLater(library, TimeSpan.FromSeconds(options.GraceTimeout), cancel.Token);
        }

        private async Task CloseLater(LocalLibraryPlugin library, TimeSpan delay, CancellationToken cancel)
        {
            try
            {
                await Delay(delay, cancel);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (cancel.IsCancellationRequested || runningGames() > 0)
            {
                return;
            }

            logger.Info($"Closing {library.Name} after the game exited (auto close clients).");
            try
            {
                library.ShutdownClient();
            }
            catch (Exception e)
            {
                logger.Error(e, $"Failed to close {library.Name}.");
            }
        }
    }
}
