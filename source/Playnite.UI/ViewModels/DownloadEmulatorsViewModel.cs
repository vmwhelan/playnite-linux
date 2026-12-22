using CommunityToolkit.Mvvm.ComponentModel;
using Playnite.Common;
using Playnite.Linux;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace Playnite.UI.ViewModels
{
    /// <summary>One emulator row: whether it's here, and how to get it.</summary>
    public class DownloadEmulatorRow
    {
        public DownloadableEmulator Emulator { get; }
        public string Name => Emulator.Name;
        public bool CanInstall => Emulator.FlatpakId != null && !Emulator.IsInstalled;
        public bool HasWebsite => !Emulator.Website.IsNullOrWhiteSpace();

        public string StatusText => Emulator.Installed switch
        {
            "Flatpak" => "Installed (Flatpak)",
            "installed" => "Installed",
            _ when !Emulator.HasLinuxBuild => "Windows only: runs with Wine",
            _ when Emulator.FlatpakId != null => "On Flathub",
            _ => "Get it from its website or your distribution"
        };

        public DownloadEmulatorRow(DownloadableEmulator emulator) => Emulator = emulator;
    }

    public class DownloadEmulatorGroup
    {
        public string Platform { get; init; }
        public List<DownloadEmulatorRow> Rows { get; init; }
    }

    /// <summary>
    /// Upstream's Download Emulators: per platform, the emulators that run it, with Install (Flathub, through your
    /// software centre when it handles appstream:// links) and Website.
    /// </summary>
    public partial class DownloadEmulatorsViewModel : ObservableObject
    {
        private List<DownloadableEmulator> windowsToo = new();
        private List<DownloadableEmulator> linux = new();

        public ObservableCollection<DownloadEmulatorGroup> Groups { get; } = new();

        [ObservableProperty] private bool linuxOnly = true;
        [ObservableProperty] private bool hideInstalled;
        [ObservableProperty] private string filterText = string.Empty;
        [ObservableProperty] private string statusText = "Looking for installed emulators…";

        partial void OnLinuxOnlyChanged(bool value) => Refresh();
        partial void OnHideInstalledChanged(bool value) => Refresh();
        partial void OnFilterTextChanged(string value) => Refresh();

        /// <summary>Opens a link; tests replace it.</summary>
        public Action<string> OpenUrl { get; set; } = url => ProcessStarter.StartUrl(url);

        /// <summary>Whether a software centre opens appstream:// links (KDE Discover, GNOME Software); tests replace it.</summary>
        public Func<bool> HasAppStreamHandler { get; set; } = DefaultHasAppStreamHandler;

        /// <summary>Finds emulators on this computer; tests replace it.</summary>
        public Func<List<DetectedEmulator>> DetectInstalled { get; set; } = () => LinuxEmulators.Detect(EmulatorsViewModel.Definitions);

        public async Task Load()
        {
            var detected = await Task.Run(() =>
            {
                try
                {
                    return DetectInstalled();
                }
                catch (Exception e)
                {
                    Playnite.SDK.LogManager.GetLogger().Warn($"Looking for installed emulators failed: {e.Message}");
                    return new List<DetectedEmulator>();
                }
            });
            windowsToo = EmulatorDownloads.List(Playnite.Emulators.Emulation.Platforms, EmulatorsViewModel.Definitions, detected, linuxOnly: false);
            linux = windowsToo.Where(a => a.HasLinuxBuild).ToList();
            var installed = linux.Where(a => a.IsInstalled).Select(a => a.Id).Distinct().Count();
            StatusText = installed == 0
                ? "No emulators found on this computer yet."
                : $"{installed} emulator{(installed == 1 ? " is" : "s are")} installed. Install more, then "Import installed emulators…" adds them.";
            Refresh();
        }

        private void Refresh()
        {
            var words = (FilterText ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            bool Matches(DownloadableEmulator a) => words.All(w =>
                a.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase) || a.Platform.Contains(w, StringComparison.CurrentCultureIgnoreCase));
            Groups.Clear();
            foreach (var group in (LinuxOnly ? linux : windowsToo)
                .Where(a => !HideInstalled || !a.IsInstalled)
                .Where(Matches)
                .GroupBy(a => a.Platform))
            {
                Groups.Add(new DownloadEmulatorGroup
                {
                    Platform = group.Key,
                    Rows = group.OrderByDescending(a => a.IsInstalled).ThenBy(a => a.FlatpakId == null)
                        .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).Select(a => new DownloadEmulatorRow(a)).ToList()
                });
            }

            OnPropertyChanged(nameof(IsEmpty));
        }

        public bool IsEmpty => Groups.Count == 0;

        public void Install(DownloadEmulatorRow row)
        {
            if (row?.Emulator.FlatpakId == null)
            {
                return;
            }

            OpenUrl(HasAppStreamHandler() ? row.Emulator.AppStreamUrl : row.Emulator.FlathubUrl);
        }

        public void OpenWebsite(DownloadEmulatorRow row)
        {
            if (row?.HasWebsite == true)
            {
                OpenUrl(row.Emulator.Website);
            }
        }

        private static bool DefaultHasAppStreamHandler()
        {
            try
            {
                var start = new ProcessStartInfo("xdg-mime", "query default x-scheme-handler/appstream")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false
                };
                using var process = Process.Start(start);
                var output = process.StandardOutput.ReadToEnd().Trim();
                process.WaitForExit(3000);
                return output.Length > 0;
            }
            catch
            {
                return false;
            }
        }
    }
}
