using Avalonia.Controls;
using Avalonia.Interactivity;
using Playnite.UI.ViewModels;
using System.Linq;

namespace Playnite.UI.Views
{
    /// <summary>Upstream's Configure Emulators. Returns true when saved.</summary>
    public partial class EmulatorsWindow : Window
    {
        public EmulatorsWindow()
        {
            InitializeComponent();
        }

        private EmulatorsViewModel Model => DataContext as EmulatorsViewModel;

        /// <summary>Opens on the Auto-scan configurations tab.</summary>
        public void ShowScanConfigs() => Tabs.SelectedIndex = 1;

        private void OnSave(object sender, RoutedEventArgs e)
        {
            Model.Save();
            Close(true);
        }

        private void OnCancel(object sender, RoutedEventArgs e) => Close(false);

        private async void OnDownload(object sender, RoutedEventArgs e)
        {
            var model = new DownloadEmulatorsViewModel();
            var window = new DownloadEmulatorsWindow { DataContext = model };
            _ = model.Load();
            if (await window.ShowDialog<bool>(this))
            {
                OnImport(sender, e);
            }
        }

        private async void OnImport(object sender, RoutedEventArgs e)
        {
            var wizard = new EmulatorImportViewModel(Model.IsAdded);
            var window = new EmulatorImportWindow { DataContext = wizard };
            var start = wizard.Detect();
            var chosen = await window.ShowDialog<System.Collections.Generic.List<Playnite.Linux.DetectedEmulator>>(this);
            await start;
            if (chosen?.Count > 0)
            {
                Model.AddDetected(chosen);
                Model.StatusText = $"Added {chosen.Count} emulator{(chosen.Count == 1 ? "" : "s")}; Save keeps them.";
            }
        }

        private void OnAddEmulator(object sender, RoutedEventArgs e) => Model.AddEmulator();

        private void OnCopyEmulator(object sender, RoutedEventArgs e) => Model.CopyEmulator();

        private async void OnRemoveEmulator(object sender, RoutedEventArgs e)
        {
            var emulator = Model.SelectedEmulator;
            var games = Model.GamesUsing(emulator);
            if (games > 0)
            {
                var answer = await MessageDialog.Show(this, "Remove Emulator",
                    $"{games} game{(games == 1 ? " uses" : "s use")} {emulator.Name} to start. They won't start until they're given another emulator.",
                    "Remove", "Cancel");
                if (answer != 0)
                {
                    return;
                }
            }

            Model.RemoveEmulator();
        }

        private async void OnBrowseInstallDir(object sender, RoutedEventArgs e)
        {
            if (Model.SelectedEmulator is EmulatorItem emulator)
            {
                emulator.InstallDir = await EditGameWindow.PickFolder(this, "Emulator's installation folder") ?? emulator.InstallDir;
            }
        }

        /// <summary>Add: a blank profile, or one from the emulator's specification.</summary>
        private void OnAddProfile(object sender, RoutedEventArgs e)
        {
            var fromSpec = Model.SpecificationProfiles();
            if (fromSpec.Count == 0)
            {
                Model.AddProfile();
                return;
            }

            var menu = new ContextMenu();
            var blank = new MenuItem { Header = "New Profile" };
            blank.Click += (_, _) => Model.AddProfile();
            menu.Items.Add(blank);
            var spec = new MenuItem { Header = $"From {Model.SelectedEmulator.Definition.Name} Specification" };
            foreach (var profile in fromSpec)
            {
                var item = new MenuItem { Header = profile.Name };
                item.Click += (_, _) => Model.AddSpecificationProfile(profile);
                spec.Items.Add(item);
            }

            menu.Items.Add(spec);
            menu.Open(sender as Control);
        }

        private void OnCopyProfile(object sender, RoutedEventArgs e) => Model.CopyProfile();

        private void OnRemoveProfile(object sender, RoutedEventArgs e) => Model.RemoveProfile();

        private async void OnBrowseExecutable(object sender, RoutedEventArgs e)
        {
            if (Model.SelectedEmulator?.SelectedProfile is ProfileItem profile)
            {
                profile.Executable = await EditGameWindow.PickFile(this, "Emulator program or AppImage") ?? profile.Executable;
            }
        }

        private void OnAddScanConfig(object sender, RoutedEventArgs e) => Model.AddScanConfig();

        private void OnCopyScanConfig(object sender, RoutedEventArgs e) => Model.CopyScanConfig();

        private void OnRemoveScanConfig(object sender, RoutedEventArgs e) => Model.RemoveScanConfig();

        private void OnAddEsDe(object sender, RoutedEventArgs e) => Model.AddEsDeConfigs();

        private void OnRemoveExclusion(object sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is string text)
            {
                Model.SelectedScanConfig?.RemoveExclusion(text);
            }
        }
    }
}
