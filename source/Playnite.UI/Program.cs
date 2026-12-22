using Avalonia;
using System;

namespace Playnite.UI
{
    internal static class Program
    {
        /// <summary>Receives requests from later starts; null when not started through Main (tests).</summary>
        public static Services.SingleInstance Instance { get; private set; }

        /// <summary>What a second start asks the running Playnite to do.</summary>
        public static string RequestFor(StartupOptions options) =>
            options.StartGameId is Guid id ? $"start {id}"
            : options.Fullscreen ? "fullscreen"
            : options.Desktop ? "desktop"
            : "show";

        [STAThread]
        public static int Main(string[] args)
        {
            StartupOptions.Current = StartupOptions.Parse(args);
            var options = StartupOptions.Current;
            // Keyed on the data folder actually used, not the folder Playnite was started from: Sunshine,
            // autostart and a terminal start from different ones and must still find the running copy.
            Instance = new Services.SingleInstance(string.IsNullOrEmpty(options.UserDataDir) ? Playnite.PlaynitePaths.ConfigRootPath : options.UserDataDir);
            // A second start hands its request to the running Playnite: play a game, switch mode
            // (--fullscreen from Moonlight/Sunshine, --desktop when the stream ends), or just come to the front.
            if (options.DataAction)
            {
                // Handed a backup or restore: the copy that started us is closing its library first.
                if (!Instance.WaitForExit(TimeSpan.FromSeconds(60)))
                {
                    Console.Error.WriteLine("Playnite is still running; the backup or restore runs at its next start.");
                    return 1;
                }
            }
            else if (Instance.TrySend(RequestFor(options)))
            {
                return 0; // the running Playnite takes it from here
            }

            Instance.Listen();
            try
            {
                return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            }
            finally
            {
                Instance.Dispose();
            }
        }

        // Also used by the Avalonia previewer.
        public static AppBuilder BuildAvaloniaApp()
        {
            return AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .WithInterFont()
                .LogToTrace();
        }
    }
}
