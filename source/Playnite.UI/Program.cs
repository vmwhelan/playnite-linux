using Avalonia;
using System;

namespace Playnite.UI
{
    internal static class Program
    {
        /// <summary>Receives requests from later starts; null when not started through Main (tests).</summary>
        public static Services.SingleInstance Instance { get; private set; }

        [STAThread]
        public static int Main(string[] args)
        {
            StartupOptions.Current = StartupOptions.Parse(args);
            var options = StartupOptions.Current;
            Instance = new Services.SingleInstance(options.UserDataDir);
            if (Instance.TrySend(options.StartGameId is Guid id ? $"start {id}" : "show"))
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
