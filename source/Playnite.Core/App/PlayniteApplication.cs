using Playnite.Database;
using Playnite.Plugins;
using Playnite.SDK;
using Playnite.Services;
using Playnite.Settings;
using System.Collections.Generic;
using System.Threading;

namespace Playnite
{
    /// <summary>
    /// Linux port: the parts of upstream's PlayniteApplication that core code reaches
    /// through PlayniteApplication.Current. The Avalonia app derives from it and owns
    /// startup, windows and theming. Upstream's WPF class is not compiled.
    /// </summary>
    public abstract class PlayniteApplication : ObservableObject
    {
        public static PlayniteApplication Current { get; private set; }

        public ApplicationMode Mode { get; protected set; }
        public PlayniteSettings AppSettings { get; set; }
        public ExtensionFactory Extensions { get; set; }
        public GameDatabase Database { get; set; }
        public DiscordManager Discord { get; set; }
        public SynchronizationContext SyncContext { get; protected set; }
        public ServicesClient ServicesClient { get; protected set; }

        protected PlayniteApplication(ApplicationMode mode)
        {
            Mode = mode;
            Current = this;
        }
    }
}
