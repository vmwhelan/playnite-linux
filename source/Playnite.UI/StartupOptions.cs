using System;

namespace Playnite.UI
{
    public class StartupOptions
    {
        public static StartupOptions Current { get; set; } = new StartupOptions();

        /// <summary>--fullscreen: start in fullscreen (controller) mode.</summary>
        public bool Fullscreen { get; set; }

        /// <summary>--desktop: start in desktop mode even if fullscreen is the configured default.</summary>
        public bool Desktop { get; set; }

        /// <summary>--user-data-dir PATH: use another user data directory.</summary>
        public string UserDataDir { get; set; }

        public static StartupOptions Parse(string[] args)
        {
            var options = new StartupOptions();
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--fullscreen":
                        options.Fullscreen = true;
                        break;
                    case "--desktop":
                        options.Desktop = true;
                        break;
                    case "--user-data-dir" when i + 1 < args.Length:
                        options.UserDataDir = args[++i];
                        break;
                }
            }

            return options;
        }
    }
}
