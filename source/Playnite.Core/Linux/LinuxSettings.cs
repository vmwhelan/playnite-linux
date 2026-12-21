using Playnite.SDK;
using System;
using System.Collections.Generic;

namespace Playnite.Linux
{
    /// <summary>
    /// Settings that only exist in the Linux port. Stored in config.json under "Linux";
    /// Windows Playnite ignores the key.
    /// </summary>
    public class LinuxSettings : ObservableObject
    {
        private WindowsRunner windowsRunner = WindowsRunner.Auto;
        public WindowsRunner WindowsRunner
        {
            get => windowsRunner;
            set
            {
                windowsRunner = value;
                OnPropertyChanged();
            }
        }

        private string protonPath = WindowsCompat.DefaultProtonPath;
        /// <summary>PROTONPATH for umu-run: a Proton folder, or "GE-Proton" for the latest Proton GE.</summary>
        public string ProtonPath
        {
            get => protonPath;
            set
            {
                protonPath = value;
                OnPropertyChanged();
            }
        }

        private List<Guid> disabledLibraries = new List<Guid>();
        /// <summary>Built-in libraries (by plugin id) that library updates skip.</summary>
        public List<Guid> DisabledLibraries
        {
            get => disabledLibraries;
            set
            {
                disabledLibraries = value ?? new List<Guid>();
                OnPropertyChanged();
            }
        }

        private string steamApiKey;
        /// <summary>
        /// Optional Steam Web API key. When set, library updates also list owned games that
        /// aren't installed. Without a key Playnite makes no Steam web requests.
        /// </summary>
        public string SteamApiKey
        {
            get => steamApiKey;
            set
            {
                steamApiKey = value;
                OnPropertyChanged();
            }
        }

        private bool downloadMetadataForNewGames;
        /// <summary>After a library update, fetch metadata from the Steam Store for games that have none.</summary>
        public bool DownloadMetadataForNewGames
        {
            get => downloadMetadataForNewGames;
            set
            {
                downloadMetadataForNewGames = value;
                OnPropertyChanged();
            }
        }

        public bool IsLibraryEnabled(Guid pluginId) => !DisabledLibraries.Contains(pluginId);

        public void SetLibraryEnabled(Guid pluginId, bool enabled)
        {
            var list = new List<Guid>(DisabledLibraries);
            list.Remove(pluginId);
            if (!enabled)
            {
                list.Add(pluginId);
            }

            DisabledLibraries = list;
        }

        /// <summary>Applies the runner settings to the process-wide launcher.</summary>
        public void Apply()
        {
            WindowsCompat.Runner = WindowsRunner;
            WindowsCompat.ProtonPath = ProtonPath.IsNullOrWhiteSpace() ? WindowsCompat.DefaultProtonPath : ProtonPath;
        }
    }
}
