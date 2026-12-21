using Avalonia;
using System;

namespace Playnite.UI
{
    internal static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            StartupOptions.Current = StartupOptions.Parse(args);
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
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
