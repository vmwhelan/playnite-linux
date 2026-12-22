using CommunityToolkit.Mvvm.ComponentModel;
using Playnite.Common;
using Playnite.Database;
using Playnite.Emulators;
using Playnite.Linux;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace Playnite.UI.ViewModels
{
    /// <summary>A platform with a check box, for a profile's platform list.</summary>
    public partial class PlatformChoice : ObservableObject
    {
        public PlatformChoice(Platform platform, bool isChecked)
        {
            Platform = platform;
            this.isChecked = isChecked;
        }

        public Platform Platform { get; }
        public string Name => Platform.Name;

        [ObservableProperty]
        private bool isChecked;
    }

    /// <summary>A profile being edited in Configure Emulators: the program, its arguments, platforms and file types.</summary>
    public partial class ProfileItem : ObservableObject
    {
        public ProfileItem(CustomEmulatorProfile profile, IEnumerable<Platform> platforms)
        {
            Profile = profile;
            name = profile.Name;
            executable = profile.Executable;
            arguments = profile.Arguments;
            workingDirectory = profile.WorkingDirectory;
            extensionsText = string.Join(", ", profile.ImageExtensions ?? new List<string>());
            PlatformChoices = platforms.Select(p => new PlatformChoice(p, profile.Platforms?.Contains(p.Id) == true)).ToList();
            foreach (var choice in PlatformChoices)
            {
                choice.PropertyChanged += (_, _) => OnPropertyChanged(nameof(PlatformsText));
            }
        }

        public CustomEmulatorProfile Profile { get; }
        public string Id => Profile.Id;
        public List<PlatformChoice> PlatformChoices { get; }

        [ObservableProperty]
        private string name;

        [ObservableProperty]
        private string executable;

        [ObservableProperty]
        private string arguments;

        [ObservableProperty]
        private string workingDirectory;

        [ObservableProperty]
        private string extensionsText;

        public string PlatformsText
        {
            get
            {
                var names = PlatformChoices.Where(a => a.IsChecked).Select(a => a.Name).ToList();
                return names.Count == 0 ? "None" : string.Join(", ", names);
            }
        }

        public override string ToString() => Name;

        public CustomEmulatorProfile ToProfile()
        {
            Profile.Name = Name.IsNullOrWhiteSpace() ? "Default" : Name.Trim();
            Profile.Executable = Executable?.Trim();
            Profile.Arguments = Arguments?.Trim();
            Profile.WorkingDirectory = WorkingDirectory.IsNullOrWhiteSpace() ? null : WorkingDirectory.Trim();
            Profile.ImageExtensions = SplitExtensions(ExtensionsText);
            Profile.Platforms = PlatformChoices.Where(a => a.IsChecked).Select(a => a.Platform.Id).ToList();
            return Profile;
        }

        public static List<string> SplitExtensions(string text) =>
            (text ?? string.Empty).Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(a => a.Trim().TrimStart('*').TrimStart('.').ToLowerInvariant())
                .Where(a => a.Length > 0).Distinct().ToList();
    }

    /// <summary>An emulator being edited in Configure Emulators.</summary>
    public partial class EmulatorItem : ObservableObject
    {
        private readonly IReadOnlyList<Platform> platforms;

        public EmulatorItem(Emulator emulator, IReadOnlyList<Platform> platforms)
        {
            Emulator = emulator;
            this.platforms = platforms;
            name = emulator.Name;
            installDir = emulator.InstallDir;
            definition = EmulatorsViewModel.Definitions.FirstOrDefault(a => a.Id == emulator.BuiltInConfigId) ?? EmulatorsViewModel.NoDefinition;
            foreach (var profile in emulator.CustomProfiles ?? new ObservableCollection<CustomEmulatorProfile>())
            {
                Profiles.Add(new ProfileItem(profile.GetCopy(), platforms));
            }

            selectedProfile = Profiles.FirstOrDefault();
        }

        public Emulator Emulator { get; }
        public Guid Id => Emulator.Id;
        public ObservableCollection<ProfileItem> Profiles { get; } = new();

        [ObservableProperty]
        private string name;

        [ObservableProperty]
        private string installDir;

        [ObservableProperty]
        private EmulatorDefinition definition;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasProfile))]
        private ProfileItem selectedProfile;

        public bool HasProfile => SelectedProfile != null;

        public override string ToString() => Name;

        public ProfileItem AddProfile(CustomEmulatorProfile profile = null)
        {
            profile ??= new CustomEmulatorProfile
            {
                Name = Profiles.Count == 0 ? "Default" : "New Profile",
                Executable = Profiles.FirstOrDefault()?.Executable,
                Arguments = "\"{ImagePath}\""
            };
            var item = new ProfileItem(profile, platforms);
            Profiles.Add(item);
            SelectedProfile = item;
            return item;
        }

        public Emulator ToEmulator()
        {
            Emulator.Name = Name.IsNullOrWhiteSpace() ? "Emulator" : Name.Trim();
            Emulator.InstallDir = InstallDir.IsNullOrWhiteSpace() ? null : InstallDir.Trim();
            Emulator.BuiltInConfigId = Definition == EmulatorsViewModel.NoDefinition ? null : Definition.Id;
            Emulator.BuiltinProfiles = new ObservableCollection<BuiltInEmulatorProfile>();
            Emulator.CustomProfiles = new ObservableCollection<CustomEmulatorProfile>(Profiles.Select(a => a.ToProfile()));
            return Emulator;
        }
    }

    /// <summary>A scan configuration being edited (Configure Emulators › Auto-scan configurations, or set up in Emulated Game).</summary>
    public partial class ScanConfigItem : ObservableObject
    {
        public static IReadOnlyList<PlayActionChoice> PlayActionChoices { get; } = new[]
        {
            new PlayActionChoice(ScannerConfigPlayActionSettings.ScannerSettings, "Use scanner settings"),
            new PlayActionChoice(ScannerConfigPlayActionSettings.SelectProfiteOnStart, "Choose profile on start"),
            new PlayActionChoice(ScannerConfigPlayActionSettings.SelectEmulatorOnStart, "Choose emulator on start")
        };

        public static readonly Platform NoPlatform = new Platform("None") { Id = Guid.Empty };

        private readonly Func<IEnumerable<EmulatorItem>> emulators;

        public ScanConfigItem(GameScannerConfig config, Func<IEnumerable<EmulatorItem>> emulators, IReadOnlyList<Platform> platforms)
        {
            Config = config;
            this.emulators = emulators;
            OverridePlatforms = new[] { NoPlatform }.Concat(platforms).ToList();
            name = config.Name;
            directory = config.Directory;
            selectedEmulator = emulators().FirstOrDefault(a => a.Id == config.EmulatorId);
            selectedProfile = selectedEmulator?.Profiles.FirstOrDefault(a => a.Id == config.EmulatorProfileId);
            overridePlatform = OverridePlatforms.FirstOrDefault(a => a.Id == config.OverridePlatformId) ?? NoPlatform;
            playAction = PlayActionChoices.FirstOrDefault(a => a.Value == config.PlayActionSettings) ?? PlayActionChoices[0];
            inGlobalUpdate = config.InGlobalUpdate;
            importWithRelativePaths = config.ImportWithRelativePaths;
            scanSubfolders = config.ScanSubfolders;
            scanInsideArchives = config.ScanInsideArchives;
            mergeRelatedFiles = config.MergeRelatedFiles;
            Exclusions = new ObservableCollection<string>(
                (config.ExcludedFiles ?? new List<string>()).Select(a => "File: " + a)
                .Concat((config.ExcludedDirectories ?? new List<string>()).Select(a => "Folder: " + a)));
        }

        public GameScannerConfig Config { get; }
        public IEnumerable<EmulatorItem> Emulators => emulators();
        public List<Platform> OverridePlatforms { get; }
        public ObservableCollection<string> Exclusions { get; }

        [ObservableProperty]
        private string name;

        [ObservableProperty]
        private string directory;

        [ObservableProperty]
        private EmulatorItem selectedEmulator;

        [ObservableProperty]
        private ProfileItem selectedProfile;

        [ObservableProperty]
        private Platform overridePlatform;

        [ObservableProperty]
        private PlayActionChoice playAction;

        [ObservableProperty]
        private bool inGlobalUpdate;

        [ObservableProperty]
        private bool importWithRelativePaths;

        [ObservableProperty]
        private bool scanSubfolders;

        [ObservableProperty]
        private bool scanInsideArchives;

        [ObservableProperty]
        private bool mergeRelatedFiles;

        /// <summary>Set up in the Emulated Game window, which offers saving it instead of the bulk scan option.</summary>
        public bool ShowSave { get; init; }

        /// <summary>Emulated Game window: keep this configuration in Configure Emulators.</summary>
        [ObservableProperty]
        private bool save;

        /// <summary>Emulated Game window: the setup's form is shown (ES-DE's systems start folded).</summary>
        [ObservableProperty]
        private bool isExpanded = true;

        /// <summary>"Emulator · Profile · folder", for a folded setup.</summary>
        public string Summary =>
            $"{SelectedEmulator?.Name ?? "No emulator"} · {SelectedProfile?.Name ?? "no profile"} · {(Directory.IsNullOrWhiteSpace() ? "no folder" : Directory)}";

        partial void OnSelectedEmulatorChanged(EmulatorItem value)
        {
            if (SelectedProfile == null || value?.Profiles.Contains(SelectedProfile) != true)
            {
                SelectedProfile = value?.Profiles.FirstOrDefault();
            }

            OnPropertyChanged(nameof(Summary));
        }

        partial void OnSelectedProfileChanged(ProfileItem value) => OnPropertyChanged(nameof(Summary));

        partial void OnDirectoryChanged(string value) => OnPropertyChanged(nameof(Summary));

        public void RefreshEmulators() => OnPropertyChanged(nameof(Emulators));

        public void RemoveExclusion(string text) => Exclusions.Remove(text);

        public string DisplayName => Name.IsNullOrWhiteSpace() ? "(unnamed)" : Name;

        partial void OnNameChanged(string value) => OnPropertyChanged(nameof(DisplayName));

        public override string ToString() => DisplayName;

        public GameScannerConfig ToConfig()
        {
            Config.Name = Name?.Trim();
            Config.Directory = Directory?.Trim();
            Config.EmulatorId = SelectedEmulator?.Id ?? Guid.Empty;
            Config.EmulatorProfileId = SelectedProfile?.Id;
            Config.OverridePlatformId = OverridePlatform?.Id ?? Guid.Empty;
            Config.PlayActionSettings = PlayAction?.Value ?? ScannerConfigPlayActionSettings.ScannerSettings;
            Config.InGlobalUpdate = InGlobalUpdate;
            Config.ImportWithRelativePaths = ImportWithRelativePaths;
            Config.ScanSubfolders = ScanSubfolders;
            Config.ScanInsideArchives = ScanInsideArchives;
            Config.MergeRelatedFiles = MergeRelatedFiles;
            Config.ExcludedFiles = Exclusions.Where(a => a.StartsWith("File: ")).Select(a => a.Substring(6)).ToList();
            Config.ExcludedDirectories = Exclusions.Where(a => a.StartsWith("Folder: ")).Select(a => a.Substring(8)).ToList();
            return Config;
        }

        public static GameScannerConfig NewConfig() => new GameScannerConfig
        {
            Name = "Config",
            InGlobalUpdate = true,
            ImportWithRelativePaths = true,
            ScanSubfolders = true,
            ScanInsideArchives = true,
            MergeRelatedFiles = true
        };
    }

    public sealed record PlayActionChoice(ScannerConfigPlayActionSettings Value, string Name)
    {
        public override string ToString() => Name;
    }

    /// <summary>Upstream's Configure Emulators: emulators with their profiles, and auto-scan configurations. Changes apply on Save.</summary>
    public partial class EmulatorsViewModel : ObservableObject
    {
        public static readonly EmulatorDefinition NoDefinition = new EmulatorDefinition { Id = null, Name = "None" };

        private static List<EmulatorDefinition> definitions;

        public static List<EmulatorDefinition> Definitions => definitions ??= Emulation.Definitions.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();

        public List<EmulatorDefinition> DefinitionChoices { get; } = new[] { NoDefinition }.Concat(Definitions).ToList();

        /// <param name="home">Home folder ES-DE is looked for in (tests use a temporary one).</param>
        public EmulatorsViewModel(GameDatabase database, string home = null)
        {
            this.home = home;
            Database = database;
            ReloadPlatforms();
            foreach (var emulator in database.Emulators.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                Emulators.Add(new EmulatorItem(emulator.GetCopy(), Platforms));
            }

            foreach (var config in database.GameScanners.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                ScanConfigs.Add(new ScanConfigItem(config.GetClone(), () => Emulators, Platforms));
            }

            selectedEmulator = Emulators.FirstOrDefault();
            selectedScanConfig = ScanConfigs.FirstOrDefault();
            EsDeFolder = EsDe.FindDataFolder(home);
        }

        private readonly string home;

        public GameDatabase Database { get; }
        public List<Platform> Platforms { get; private set; }
        public ObservableCollection<EmulatorItem> Emulators { get; } = new();
        public ObservableCollection<ScanConfigItem> ScanConfigs { get; } = new();
        public string EsDeFolder { get; }
        public bool HasEsDe => EsDeFolder != null;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasEmulator))]
        private EmulatorItem selectedEmulator;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasScanConfig))]
        private ScanConfigItem selectedScanConfig;

        [ObservableProperty]
        private string statusText;

        public bool HasEmulator => SelectedEmulator != null;
        public bool HasScanConfig => SelectedScanConfig != null;

        private void ReloadPlatforms() =>
            Platforms = Database.Platforms.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        public void AddEmulator()
        {
            var item = new EmulatorItem(new Emulator("New Emulator") { CustomProfiles = new ObservableCollection<CustomEmulatorProfile>() }, Platforms);
            item.AddProfile();
            Emulators.Add(item);
            SelectedEmulator = item;
        }

        public void CopyEmulator()
        {
            if (SelectedEmulator == null)
            {
                return;
            }

            var copy = SelectedEmulator.ToEmulator().GetCopy();
            copy.Id = Guid.NewGuid();
            copy.Name += " (copy)";
            foreach (var profile in copy.CustomProfiles)
            {
                profile.Id = $"#custom_{Guid.NewGuid()}";
            }

            var item = new EmulatorItem(copy, Platforms);
            Emulators.Add(item);
            SelectedEmulator = item;
        }

        public void RemoveEmulator()
        {
            if (SelectedEmulator == null)
            {
                return;
            }

            var index = Emulators.IndexOf(SelectedEmulator);
            Emulators.Remove(SelectedEmulator);
            SelectedEmulator = Emulators.Count == 0 ? null : Emulators[Math.Min(index, Emulators.Count - 1)];
            RefreshScanConfigs();
        }

        /// <summary>Number of games whose play actions use the selected emulator.</summary>
        public int GamesUsing(EmulatorItem emulator) =>
            emulator == null ? 0 : Database.Games.Count(g => g.GameActions?.Any(a => a.Type == GameActionType.Emulator && a.EmulatorId == emulator.Id) == true);

        public void AddProfile() => SelectedEmulator?.AddProfile();

        public void CopyProfile()
        {
            var profile = SelectedEmulator?.SelectedProfile;
            if (profile == null)
            {
                return;
            }

            var copy = profile.ToProfile().GetCopy();
            copy.Id = $"#custom_{Guid.NewGuid()}";
            copy.Name += " (copy)";
            SelectedEmulator.AddProfile(copy);
        }

        public void RemoveProfile()
        {
            var emulator = SelectedEmulator;
            if (emulator?.SelectedProfile == null)
            {
                return;
            }

            var index = emulator.Profiles.IndexOf(emulator.SelectedProfile);
            emulator.Profiles.Remove(emulator.SelectedProfile);
            emulator.SelectedProfile = emulator.Profiles.Count == 0 ? null : emulator.Profiles[Math.Min(index, emulator.Profiles.Count - 1)];
        }

        /// <summary>Profiles of the emulator's specification that can be added (Linux arguments, RetroArch cores that are installed).</summary>
        public List<DetectedEmulatorProfile> SpecificationProfiles()
        {
            var definition = SelectedEmulator?.Definition;
            if (definition == null || definition == NoDefinition)
            {
                return new List<DetectedEmulatorProfile>();
            }

            var info = LinuxEmulators.Known.TryGetValue(definition.Id, out var known) ? known : new LinuxEmulatorInfo();
            var isFlatpak = SelectedEmulator.Profiles.Any(a => a.Arguments?.StartsWith("run ") == true && a.Executable?.EndsWith("/flatpak") == true);
            return LinuxEmulators.Profiles(definition, info, new EmulatorEnvironment(), isFlatpak);
        }

        public void AddSpecificationProfile(DetectedEmulatorProfile profile)
        {
            if (SelectedEmulator == null)
            {
                return;
            }

            var template = SelectedEmulator.Profiles.FirstOrDefault();
            var prefix = template?.Arguments?.StartsWith("run ") == true && template.Executable?.EndsWith("/flatpak") == true
                ? string.Join(' ', template.Arguments.Split(' ').Take(2)) + " "
                : string.Empty;
            var platformIds = Database.Platforms.Add(profile.Platforms.Select(a => (MetadataProperty)new MetadataSpecProperty(a)).ToList()).Select(a => a.Id).ToList();
            if (platformIds.Any(id => Platforms.All(p => p.Id != id)))
            {
                ReloadPlatforms();
            }

            SelectedEmulator.AddProfile(new CustomEmulatorProfile
            {
                Name = profile.Name,
                Executable = template?.Executable,
                Arguments = prefix + profile.Arguments,
                ImageExtensions = profile.ImageExtensions.ToList(),
                Platforms = platformIds
            });
        }

        /// <summary>Adds emulators chosen in the Emulation Import Wizard.</summary>
        public void AddDetected(IEnumerable<DetectedEmulator> detected)
        {
            EmulatorItem last = null;
            foreach (var found in detected)
            {
                // Platforms are created as needed, so the profile lists see them.
                var emulator = LinuxEmulators.CreateEmulator(found, Database);
                ReloadPlatforms();
                last = new EmulatorItem(emulator, Platforms);
                Emulators.Add(last);
            }

            if (last != null)
            {
                SelectedEmulator = last;
                RefreshScanConfigs();
            }
        }

        /// <summary>Emulators already set up (saved or added in this window), so the wizard can hide them.</summary>
        public bool IsAdded(DetectedEmulator detected) =>
            Emulators.Any(e => (e.Definition?.Id == detected.DefinitionId)
                && e.Profiles.Any(p => p.Executable == detected.Executable
                    && (detected.ArgumentsPrefix.IsNullOrEmpty() || p.Arguments?.StartsWith(detected.ArgumentsPrefix, StringComparison.Ordinal) == true)));

        public void AddScanConfig()
        {
            var item = new ScanConfigItem(ScanConfigItem.NewConfig(), () => Emulators, Platforms);
            item.SelectedEmulator = SelectedEmulator ?? Emulators.FirstOrDefault();
            ScanConfigs.Add(item);
            SelectedScanConfig = item;
        }

        public void CopyScanConfig()
        {
            if (SelectedScanConfig == null)
            {
                return;
            }

            var copy = SelectedScanConfig.ToConfig().GetClone();
            copy.Id = Guid.NewGuid();
            copy.Name += " (copy)";
            var item = new ScanConfigItem(copy, () => Emulators, Platforms);
            ScanConfigs.Add(item);
            SelectedScanConfig = item;
        }

        public void RemoveScanConfig()
        {
            if (SelectedScanConfig == null)
            {
                return;
            }

            var index = ScanConfigs.IndexOf(SelectedScanConfig);
            ScanConfigs.Remove(SelectedScanConfig);
            SelectedScanConfig = ScanConfigs.Count == 0 ? null : ScanConfigs[Math.Min(index, ScanConfigs.Count - 1)];
        }

        /// <summary>One scan configuration per ES-DE system folder with games, using the emulators set up here.</summary>
        public int AddEsDeConfigs()
        {
            if (EsDeFolder == null)
            {
                return 0;
            }

            var emulators = Emulators.Select(a => a.ToEmulator()).ToList();
            var skipped = new List<string>();
            var existing = ScanConfigs.Select(a => a.ToConfig()).ToList();
            var configs = EmulatedImport.ConfigsFromEsDe(EsDeFolder, EsDe.FindRomFolder(EsDeFolder, home), Database, existing, skipped, emulators);
            foreach (var config in configs)
            {
                ScanConfigs.Add(new ScanConfigItem(config, () => Emulators, Platforms));
            }

            if (configs.Count > 0)
            {
                SelectedScanConfig = ScanConfigs[ScanConfigs.Count - configs.Count];
            }

            StatusText = configs.Count == 0 && skipped.Count == 0
                ? "Every ES-DE system with games is set up already."
                : $"Added {configs.Count} ES-DE system{(configs.Count == 1 ? "" : "s")}."
                    + (skipped.Count == 0 ? "" : $" No emulator set up for: {string.Join(", ", skipped)}.");
            return configs.Count;
        }

        private void RefreshScanConfigs()
        {
            foreach (var config in ScanConfigs)
            {
                config.RefreshEmulators();
                if (config.SelectedEmulator != null && !Emulators.Contains(config.SelectedEmulator))
                {
                    config.SelectedEmulator = null;
                }
            }
        }

        /// <summary>Writes every change to the database.</summary>
        public void Save()
        {
            using (Database.BufferedUpdate())
            {
                var keptEmulators = Emulators.Select(a => a.ToEmulator()).ToList();
                foreach (var removed in Database.Emulators.Where(a => keptEmulators.All(k => k.Id != a.Id)).ToList())
                {
                    Database.Emulators.Remove(removed);
                }

                foreach (var emulator in keptEmulators)
                {
                    if (Database.Emulators[emulator.Id] == null)
                    {
                        Database.Emulators.Add(emulator);
                    }
                    else
                    {
                        Database.Emulators.Update(emulator);
                    }
                }

                var keptConfigs = ScanConfigs.Select(a => a.ToConfig()).ToList();
                foreach (var removed in Database.GameScanners.Where(a => keptConfigs.All(k => k.Id != a.Id)).ToList())
                {
                    Database.GameScanners.Remove(removed);
                }

                foreach (var config in keptConfigs)
                {
                    if (Database.GameScanners[config.Id] == null)
                    {
                        Database.GameScanners.Add(config);
                    }
                    else
                    {
                        Database.GameScanners.Update(config);
                    }
                }
            }
        }
    }

    /// <summary>A row in the Emulation Import Wizard.</summary>
    public partial class DetectedEmulatorRow : ObservableObject
    {
        public DetectedEmulatorRow(DetectedEmulator detected, bool isImported)
        {
            Detected = detected;
            IsImported = isImported;
            import = !isImported;
        }

        public DetectedEmulator Detected { get; }
        public bool IsImported { get; }
        public string Name => Detected.Name;
        public string Folder => Detected.SourceText;
        public string ProfilesText => Detected.Profiles.Count == 1 ? Detected.Profiles[0].Name : $"{Detected.Profiles.Count} profiles";
        public string ProfilesTip => string.Join("\n", Detected.Profiles.Select(a => a.Name));

        [ObservableProperty]
        private bool import;
    }

    /// <summary>Upstream's Emulation Import Wizard: installed emulators found on this computer, to add to Configure Emulators.</summary>
    public partial class EmulatorImportViewModel : ObservableObject
    {
        private readonly Func<DetectedEmulator, bool> isAdded;
        private readonly List<DetectedEmulatorRow> all = new();

        public EmulatorImportViewModel(Func<DetectedEmulator, bool> isAdded)
        {
            this.isAdded = isAdded;
        }

        /// <summary>Where emulators are looked for (tests replace it).</summary>
        public EmulatorEnvironment Environment { get; set; } = new EmulatorEnvironment();

        public ObservableCollection<DetectedEmulatorRow> Rows { get; } = new();

        [ObservableProperty]
        private bool hideImported = true;

        [ObservableProperty]
        private bool isBusy;

        [ObservableProperty]
        private string statusText;

        [ObservableProperty]
        private bool hasChecked;

        partial void OnHideImportedChanged(bool value) => Refresh();

        public async Task Detect()
        {
            IsBusy = true;
            StatusText = "Looking for installed emulators…";
            var found = await Task.Run(() => LinuxEmulators.Detect(Emulation.Definitions, Environment));
            Add(found);
            IsBusy = false;
            StatusText = found.Count == 0
                ? "No installed emulators found. Use Scan folder for emulators kept in a folder (AppImages, extracted downloads)."
                : $"Found {found.Count} installed emulator{(found.Count == 1 ? "" : "s")}.";
        }

        public async Task ScanFolder(string folder)
        {
            IsBusy = true;
            StatusText = $"Scanning {folder}…";
            var found = await Task.Run(() => LinuxEmulators.ScanFolder(folder, Emulation.Definitions, Environment));
            var added = Add(found);
            IsBusy = false;
            StatusText = found.Count == 0 ? $"No emulators found in {folder}." : $"Found {added} more emulator{(added == 1 ? "" : "s")} in {folder}.";
        }

        private int Add(IEnumerable<DetectedEmulator> found)
        {
            var added = 0;
            foreach (var emulator in found)
            {
                if (all.Any(a => a.Detected.DefinitionId == emulator.DefinitionId && a.Detected.Executable == emulator.Executable && a.Detected.ArgumentsPrefix == emulator.ArgumentsPrefix))
                {
                    continue;
                }

                var row = new DetectedEmulatorRow(emulator, isAdded(emulator));
                row.PropertyChanged += (_, _) => HasChecked = all.Any(a => a.Import && Rows.Contains(a));
                all.Add(row);
                added++;
            }

            Refresh();
            return added;
        }

        private void Refresh()
        {
            Rows.Clear();
            foreach (var row in all.Where(a => !HideImported || !a.IsImported).OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase))
            {
                Rows.Add(row);
            }

            HasChecked = Rows.Any(a => a.Import);
        }

        public void SelectAll(bool value)
        {
            foreach (var row in Rows)
            {
                row.Import = value;
            }
        }

        public List<DetectedEmulator> Checked() => Rows.Where(a => a.Import).Select(a => a.Detected).ToList();
    }

    /// <summary>A scanned game in Emulated Game: its name can be changed before import.</summary>
    public partial class ScannedGameRow : ObservableObject
    {
        public ScannedGameRow(ScannedGame game)
        {
            Game = game;
            import = game.Import;
            name = game.Name;
        }

        public ScannedGame Game { get; }
        public string PlatformText => string.Join(", ", Game.Platforms?.Select(a => a.Name) ?? Enumerable.Empty<string>());
        public string RegionText => string.Join(", ", Game.Regions?.Select(a => a.Name) ?? Enumerable.Empty<string>());
        public string FilesText => string.Join(", ", Game.Roms?.Select(a => System.IO.Path.GetFileName(a.Path)) ?? Enumerable.Empty<string>());
        public string FilesTip => string.Join("\n", Game.Roms?.Select(a => a.Path) ?? Enumerable.Empty<string>());

        [ObservableProperty]
        private bool import;

        [ObservableProperty]
        private string name;

        partial void OnImportChanged(bool value) => Game.Import = value;

        partial void OnNameChanged(string value) => Game.Name = value.IsNullOrWhiteSpace() ? Game.Name : value.Trim();
    }

    /// <summary>
    /// Upstream's Emulated Game import (Add Game › Emulated Game…): set up one or more folder scans
    /// (or ES-DE's systems), scan, then pick the games to add.
    /// </summary>
    public partial class EmulatedGamesViewModel : ObservableObject
    {
        private readonly LibraryViewModel library;
        private readonly List<EmulatorItem> emulators;
        private readonly List<Platform> platforms;
        private List<Platform> newPlatforms = new();
        private List<Region> newRegions = new();
        private CancellationTokenSource cancel;
        private readonly string home;

        /// <param name="home">Home folder ES-DE is looked for in (tests use a temporary one).</param>
        public EmulatedGamesViewModel(LibraryViewModel library, string home = null)
        {
            this.library = library;
            this.home = home;
            var db = library.Database;
            platforms = db.Platforms.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            emulators = db.Emulators.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).Select(a => new EmulatorItem(a.GetCopy(), platforms)).ToList();
            SavedConfigs = db.GameScanners.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            EsDeFolder = EsDe.FindDataFolder(home);
            if (emulators.Count > 0)
            {
                AddScanner();
            }
        }

        public GameDatabase Database => library.Database;
        public bool HasEmulators => emulators.Count > 0;
        public List<GameScannerConfig> SavedConfigs { get; }
        public bool HasSavedConfigs => SavedConfigs.Count > 0;
        public string EsDeFolder { get; }
        public bool HasEsDe => EsDeFolder != null && HasEmulators;

        public ObservableCollection<ScanConfigItem> Scanners { get; } = new();
        public ObservableCollection<ScannedGameRow> Games { get; } = new();

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsResults))]
        private bool isSetup = true;

        public bool IsResults => !IsSetup;

        [ObservableProperty]
        private bool isBusy;

        [ObservableProperty]
        private string statusText;

        [ObservableProperty]
        private bool hasChecked;

        public void AddScanner()
        {
            var config = ScanConfigItem.NewConfig();
            config.Name = null;
            Scanners.Add(new ScanConfigItem(config, () => emulators, platforms) { ShowSave = true, SelectedEmulator = emulators.FirstOrDefault() });
        }

        public void AddSaved(GameScannerConfig saved)
        {
            // A copy: scanning it here doesn't change the saved configuration.
            var copy = saved.GetClone();
            copy.Id = Guid.NewGuid();
            Scanners.Add(new ScanConfigItem(copy, () => emulators, platforms) { ShowSave = true });
        }

        public void RemoveScanner(ScanConfigItem item) => Scanners.Remove(item);

        /// <summary>A scan per ES-DE system folder with games.</summary>
        public int AddEsDeSystems()
        {
            if (EsDeFolder == null)
            {
                return 0;
            }

            // Blank setups left from opening the window aren't wanted next to ES-DE's systems.
            foreach (var blank in Scanners.Where(a => a.Directory.IsNullOrWhiteSpace()).ToList())
            {
                Scanners.Remove(blank);
            }

            var skipped = new List<string>();
            var configs = EmulatedImport.ConfigsFromEsDe(EsDeFolder, EsDe.FindRomFolder(EsDeFolder, home), Database,
                Scanners.Select(a => a.ToConfig()).ToList(), skipped, emulators.Select(a => a.Emulator).ToList());
            foreach (var config in configs)
            {
                // A system already saved as a scanner keeps that scanner's exclusions.
                var saved = Database.GameScanners.FirstOrDefault(a => a.Directory == config.Directory);
                if (saved != null)
                {
                    config.ExcludedFiles = saved.ExcludedFiles?.ToList();
                    config.ExcludedDirectories = saved.ExcludedDirectories?.ToList();
                }

                Scanners.Add(new ScanConfigItem(config, () => emulators, platforms) { ShowSave = true, IsExpanded = false, Save = saved == null });
            }

            StatusText = $"Added {configs.Count} ES-DE system{(configs.Count == 1 ? "" : "s")}."
                + (skipped.Count == 0 ? "" : $" No emulator set up for: {string.Join(", ", skipped)}.");
            return configs.Count;
        }

        public async Task<bool> StartScan()
        {
            if (Scanners.Count == 0)
            {
                StatusText = "Add a folder to scan first.";
                return false;
            }

            var configs = Scanners.Select(a => a.ToConfig()).ToList();
            foreach (var (item, config) in Scanners.Zip(configs))
            {
                var problem = EmulatedImport.Validate(config, Database);
                if (problem != null)
                {
                    StatusText = $"{item.DisplayName}: {problem}";
                    return false;
                }

                if (item.Save && config.Name.IsNullOrWhiteSpace())
                {
                    var emulator = Database.Emulators[config.EmulatorId];
                    config.Name = $"{config.Directory}: {emulator.Name}: {emulator.GetProfile(config.EmulatorProfileId)?.Name}";
                }
            }

            foreach (var (item, config) in Scanners.Zip(configs).Where(a => a.First.Save))
            {
                var exists = Database.GameScanners.Any(c => c.Directory == config.Directory && c.EmulatorProfileId == config.EmulatorProfileId && c.EmulatorId == config.EmulatorId);
                if (!exists)
                {
                    Database.GameScanners.Add(config.GetClone());
                }
            }

            IsBusy = true;
            cancel = new CancellationTokenSource();
            var token = cancel.Token;
            try
            {
                var found = await Task.Run(() => EmulatedImport.Scan(configs, Database, token, out newPlatforms, out newRegions,
                    config => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        if (IsBusy)
                        {
                            StatusText = $"Scanning {config.Directory}…";
                        }
                    })));
                Games.Clear();
                foreach (var game in found.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    var row = new ScannedGameRow(game);
                    row.PropertyChanged += (_, e) =>
                    {
                        if (e.PropertyName == nameof(ScannedGameRow.Import))
                        {
                            HasChecked = Games.Any(a => a.Import);
                        }
                    };
                    Games.Add(row);
                }

                HasChecked = Games.Any(a => a.Import);
                StatusText = found.Count == 0
                    ? "No new games found: files already imported, or none with the profile's file types."
                    : $"Found {found.Count} new game{(found.Count == 1 ? "" : "s")}.";
                IsSetup = false;
                return true;
            }
            catch (OperationCanceledException)
            {
                StatusText = "Scan canceled.";
                return false;
            }
            catch (Exception e)
            {
                Playnite.SDK.LogManager.GetLogger().Error(e, "Emulated folder scan failed.");
                StatusText = $"Scan failed: {e.Message}";
                return false;
            }
            finally
            {
                IsBusy = false;
            }
        }

        public void Cancel() => cancel?.Cancel();

        /// <summary>
        /// Upstream's "Add file(s)/folder(s) to exclusion list": the rows' ROMs (or their folders) join their scanner's
        /// exclusions, in this window and in the saved scanner when there is one, and leave the list.
        /// </summary>
        public string Exclude(IList<ScannedGameRow> rows, bool folders)
        {
            var count = 0;
            var savedNames = new List<string>();
            var unsaved = false;
            foreach (var group in rows.Where(a => a.Game.SourceConfig != null).GroupBy(a => a.Game.SourceConfig))
            {
                var config = group.Key;
                var emulator = Database.Emulators[config.EmulatorId];
                var folder = PlaynitePaths.ExpandVariables(config.Directory, emulator?.InstallDir, true);
                var paths = group.SelectMany(a => a.Game.Roms ?? new ObservableCollection<ScannedRom>()).Select(a => a.Path).ToList();
                var added = EmulatedImport.AddExclusions(config, folder, paths, folders);
                count += added.Count;

                // The scanner in this window (its exclusions list is what the next scan here uses).
                var item = Scanners.FirstOrDefault(a => a.Config == config);
                foreach (var entry in added)
                {
                    item?.Exclusions.Add((folders ? "Folder: " : "File: ") + entry);
                }

                // The saved scanner, matched as Save matches it.
                var saved = Database.GameScanners.FirstOrDefault(c => c.Directory == config.Directory && c.EmulatorId == config.EmulatorId && c.EmulatorProfileId == config.EmulatorProfileId);
                if (saved != null)
                {
                    if (EmulatedImport.AddExclusions(saved, folder, paths, folders).Count > 0)
                    {
                        Database.GameScanners.Update(saved);
                    }

                    savedNames.Add(saved.Name.IsNullOrWhiteSpace() ? saved.Directory : saved.Name);
                }
                else
                {
                    unsaved = true;
                }

                // Leave the list: these rows, and (for folders) every other row inside an excluded folder.
                var excludedDirs = folders ? added.Select(a => System.IO.Path.Combine(folder, a) + System.IO.Path.DirectorySeparatorChar).ToList() : new List<string>();
                foreach (var row in Games.Where(r => group.Contains(r)
                    || (r.Game.SourceConfig == config && r.Game.Roms?.Any(rom => excludedDirs.Any(d => rom.Path.StartsWith(d, StringComparison.Ordinal))) == true)).ToList())
                {
                    row.Import = false;
                    Games.Remove(row);
                }
            }

            HasChecked = Games.Any(a => a.Import);
            var what = folders ? (count == 1 ? "1 folder" : $"{count} folders") : (count == 1 ? "1 file" : $"{count} files");
            StatusText = count == 0
                ? (folders ? "Nothing to exclude: those files sit directly in the scanned folder (exclude the files instead)." : "Those files are already excluded.")
                : savedNames.Count > 0 && !unsaved
                    ? $"Excluded {what}; the saved scanner {string.Join(", ", savedNames.Distinct())} skips {(count == 1 ? "it" : "them")} from now on."
                    : $"Excluded {what} from this scan. To keep {(count == 1 ? "it" : "them")} excluded, scan with Save on (Configure Emulators › Auto-scan configurations lists exclusions).";
            return StatusText;
        }

        public void BackToSetup()
        {
            IsSetup = true;
            StatusText = null;
        }

        public void SelectAll(bool value)
        {
            foreach (var game in Games)
            {
                game.Import = value;
            }
        }

        public List<Game> Import()
        {
            var esDeRoms = EsDeFolder == null ? null : EsDe.FindRomFolder(EsDeFolder, home);
            var added = EmulatedImport.Import(Games.Select(a => a.Game), newPlatforms, newRegions, Database, EsDeFolder, esDeRoms);
            library.SelectAfterImport(added);
            return added;
        }
    }
}
