using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Playnite.Database;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace Playnite.UI.ViewModels
{
    /// <summary>One value in a picker (a genre, a developer...); Id is empty for one typed in and not saved yet.</summary>
    public sealed partial class PickItem : ObservableObject
    {
        public PickItem(Guid id, string name, bool isChecked)
        {
            Id = id;
            Name = name;
            this.isChecked = isChecked;
        }

        public Guid Id { get; }
        public string Name { get; }

        /// <summary>For a value from a metadata source: its platform or region id, kept when it's created.</summary>
        public MetadataProperty Property { get; init; }

        [ObservableProperty]
        private bool isChecked;
    }

    /// <summary>
    /// A field that takes values from a database list, as upstream's editor drop-downs: check
    /// values, or add a new one with "+". Single fields (source, completion status) keep one.
    /// </summary>
    public sealed partial class PickerField : ObservableObject
    {
        public PickerField(string title, IEnumerable<DatabaseObject> all, IEnumerable<Guid> current, bool single = false)
        {
            Title = title;
            IsSingle = single;
            var selected = new HashSet<Guid>(current ?? Enumerable.Empty<Guid>());
            foreach (var item in all.Where(a => a != null).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                Track(new PickItem(item.Id, item.Name, selected.Contains(item.Id)));
            }
        }

        public string Title { get; }
        public bool IsSingle { get; }
        public ObservableCollection<PickItem> Items { get; } = new();

        public string Text => string.Join(", ", Items.Where(a => a.IsChecked).Select(a => a.Name));

        [ObservableProperty]
        private string search;

        public IEnumerable<PickItem> Filtered => Search.IsNullOrWhiteSpace()
            ? Items
            : Items.Where(a => a.Name.Contains(Search.Trim(), StringComparison.CurrentCultureIgnoreCase));

        partial void OnSearchChanged(string value) => OnPropertyChanged(nameof(Filtered));

        private void Track(PickItem item)
        {
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(PickItem.IsChecked))
                {
                    return;
                }

                if (IsSingle && item.IsChecked)
                {
                    foreach (var other in Items.Where(a => a != item && a.IsChecked))
                    {
                        other.IsChecked = false;
                    }
                }

                OnPropertyChanged(nameof(Text));
            };
            Items.Add(item);
        }

        /// <summary>Checks the value with this name, adding it if it's new.</summary>
        public void Add(string name, MetadataProperty property = null)
        {
            name = name?.Trim();
            if (name.IsNullOrEmpty())
            {
                return;
            }

            var item = Items.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.CurrentCultureIgnoreCase));
            if (item == null)
            {
                item = new PickItem(Guid.Empty, name, false) { Property = property };
                Track(item);
                OnPropertyChanged(nameof(Filtered));
            }

            item.IsChecked = true;
        }

        /// <summary>Sets the checked values by name (metadata download), adding new ones.</summary>
        public void SetNames(IEnumerable<string> names) => SetValues(names.Select(a => (a, (MetadataProperty)null)));

        public void SetValues(IEnumerable<(string Name, MetadataProperty Property)> values)
        {
            foreach (var item in Items.Where(a => a.IsChecked))
            {
                item.IsChecked = false;
            }

            foreach (var (name, property) in values)
            {
                Add(name, property);
            }
        }

        public List<string> CheckedNames => Items.Where(a => a.IsChecked).Select(a => a.Name).ToList();

        public bool HasValue => Items.Any(a => a.IsChecked);

        /// <summary>The checked ids, creating the new values with <paramref name="create"/>; null if none.</summary>
        public List<Guid> Resolve(Func<string, Guid> create) => Resolve(item => create(item.Name));

        public List<Guid> Resolve(Func<PickItem, Guid> create)
        {
            var ids = Items.Where(a => a.IsChecked).Select(a => a.Id == Guid.Empty ? create(a) : a.Id).Distinct().ToList();
            return ids.Count == 0 ? null : ids;
        }
    }

    public sealed partial class LinkRow : ObservableObject
    {
        [ObservableProperty]
        private string name;

        [ObservableProperty]
        private string url;
    }

    public sealed partial class RomRow : ObservableObject
    {
        [ObservableProperty]
        private string name;

        [ObservableProperty]
        private string path;
    }

    /// <summary>One game action (Actions tab), edited on a copy.</summary>
    public sealed partial class ActionRow : ObservableObject
    {
        public static IReadOnlyList<GameActionType> Types { get; } = new[] { GameActionType.File, GameActionType.URL, GameActionType.Script, GameActionType.Emulator };

        public ActionRow(GameAction action, IReadOnlyList<Emulator> emulators = null)
        {
            Action = action;
            Emulators = emulators ?? Array.Empty<Emulator>();
            selectedEmulator = Emulators.FirstOrDefault(a => a.Id == action.EmulatorId);
            Profiles = ProfilesOf(selectedEmulator);
            selectedProfile = Profiles.FirstOrDefault(a => a.Id == action.EmulatorProfileId) ?? Profiles.FirstOrDefault();
            additionalArguments = action.AdditionalArguments;
            overrideDefaultArgs = action.OverrideDefaultArgs;
            name = action.Name;
            type = action.Type;
            path = action.Path;
            arguments = action.Arguments;
            workingDir = action.WorkingDir;
            script = action.Script;
            isPlayAction = action.IsPlayAction;
        }

        public GameAction Action { get; }

        [ObservableProperty]
        private string name;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsFile), nameof(IsUrl), nameof(IsScript), nameof(IsEmulator), nameof(HasPath), nameof(HasNoEmulators), nameof(HasArguments))]
        private GameActionType type;

        [ObservableProperty]
        private string path;

        [ObservableProperty]
        private string arguments;

        [ObservableProperty]
        private string workingDir;

        [ObservableProperty]
        private string script;

        [ObservableProperty]
        private bool isPlayAction;

        /// <summary>The emulators set up in Configure Emulators, for emulator actions.</summary>
        public IReadOnlyList<Emulator> Emulators { get; }

        [ObservableProperty]
        private Emulator selectedEmulator;

        [ObservableProperty]
        private List<ProfileChoice> profiles;

        [ObservableProperty]
        private ProfileChoice selectedProfile;

        [ObservableProperty]
        private string additionalArguments;

        [ObservableProperty]
        private bool overrideDefaultArgs;

        public bool HasNoEmulators => IsEmulator && Emulators.Count == 0;

        partial void OnSelectedEmulatorChanged(Emulator value)
        {
            Profiles = ProfilesOf(value);
            SelectedProfile = Profiles.FirstOrDefault();
        }

        /// <summary>A profile to start with; "Any compatible profile" (null id) lets the game's platform decide, as upstream's "choose on startup".</summary>
        public sealed record ProfileChoice(string Id, string Name)
        {
            public override string ToString() => Name;
        }

        private static List<ProfileChoice> ProfilesOf(Emulator emulator)
        {
            var result = new List<ProfileChoice> { new ProfileChoice(null, "Any compatible profile") };
            if (emulator?.CustomProfiles != null)
            {
                result.AddRange(emulator.CustomProfiles.Select(a => new ProfileChoice(a.Id, a.Name)));
            }

            return result;
        }

        public bool IsFile => Type == GameActionType.File;
        public bool IsUrl => Type == GameActionType.URL;
        public bool IsScript => Type == GameActionType.Script;
        public bool IsEmulator => Type == GameActionType.Emulator;
        public bool HasPath => IsFile || IsUrl;
        public bool HasArguments => IsFile || (IsEmulator && OverrideDefaultArgs);

        partial void OnOverrideDefaultArgsChanged(bool value) => OnPropertyChanged(nameof(HasArguments));

        public GameAction ToAction()
        {
            var action = Action;
            action.Name = Name.IsNullOrWhiteSpace() ? "Play" : Name.Trim();
            action.Type = Type;
            action.Path = Path.IsNullOrWhiteSpace() ? null : Path.Trim();
            action.Arguments = Arguments.IsNullOrWhiteSpace() ? null : Arguments.Trim();
            action.WorkingDir = WorkingDir.IsNullOrWhiteSpace() ? null : WorkingDir.Trim();
            action.Script = Script.IsNullOrWhiteSpace() ? null : Script;
            action.IsPlayAction = IsPlayAction;
            if (Type == GameActionType.Emulator)
            {
                action.EmulatorId = SelectedEmulator?.Id ?? Guid.Empty;
                action.EmulatorProfileId = SelectedProfile?.Id;
                action.AdditionalArguments = AdditionalArguments.IsNullOrWhiteSpace() ? null : AdditionalArguments.Trim();
                action.OverrideDefaultArgs = OverrideDefaultArgs;
            }

            return action;
        }
    }

    /// <summary>An image on the Media tab: the current one, or a replacement picked from a file or a URL.</summary>
    public sealed partial class ImageSlot : ObservableObject
    {
        private readonly string currentPath;

        public ImageSlot(string title, string currentPath, int previewWidth)
        {
            Title = title;
            this.currentPath = currentPath;
            PreviewWidth = previewWidth;
            _ = LoadPreview(currentPath);
        }

        public string Title { get; }
        public int PreviewWidth { get; }

        /// <summary>A local file to use instead of the current image.</summary>
        [ObservableProperty]
        private string newPath;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasImage))]
        private bool removed;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasImage))]
        private Bitmap preview;

        [ObservableProperty]
        private string sizeText;

        public bool HasImage => Preview != null && !Removed;
        public bool IsChanged => NewPath != null || Removed;
        public bool IsEmpty => (currentPath == null || Removed) && NewPath == null;

        public async void SetFile(string path)
        {
            if (path == null)
            {
                return;
            }

            NewPath = path;
            Removed = false;
            await LoadPreview(path);
        }

        public void Remove()
        {
            NewPath = null;
            Removed = true;
            Preview = null;
            SizeText = null;
        }

        private async Task LoadPreview(string path)
        {
            if (path == null || !File.Exists(path))
            {
                return;
            }

            try
            {
                using (var stream = File.OpenRead(path))
                {
                    var full = await Task.Run(() => new Bitmap(stream));
                    SizeText = $"{full.PixelSize.Width}x{full.PixelSize.Height}px";
                    full.Dispose();
                }

                Preview = await Services.ImageLoader.LoadAsync(path, PreviewWidth);
            }
            catch (Exception e)
            {
                Playnite.SDK.LogManager.GetLogger().Warn($"Can't preview {path}: {e.Message}");
            }
        }
    }

    /// <summary>
    /// Upstream's game editor: General, Advanced, Media, Links, Installation, Actions and
    /// Scripts tabs. Everything is edited on copies and written on Save only.
    /// </summary>
    public partial class EditGameViewModel : ObservableObject
    {
        private readonly GameDatabase database;
        private readonly Guid gameId;
        private readonly bool originalInstalled;

        public EditGameViewModel(Game game, GameDatabase database, string libraryName)
        {
            this.database = database;
            gameId = game.Id;
            LibraryName = game.PluginId == Guid.Empty ? null : (libraryName ?? "another library");

            // General
            name = game.Name;
            sortingName = game.SortingName;
            releaseDate = game.ReleaseDate?.Serialize();
            description = game.Description;
            userScore = game.UserScore?.ToString();
            criticScore = game.CriticScore?.ToString();
            communityScore = game.CommunityScore?.ToString();
            Platforms = new PickerField("Platform", database.Platforms, game.PlatformIds);
            Genres = new PickerField("Genres", database.Genres, game.GenreIds);
            Developers = new PickerField("Developers", database.Companies, game.DeveloperIds);
            Publishers = new PickerField("Publishers", database.Companies, game.PublisherIds);
            Categories = new PickerField("Categories", database.Categories, game.CategoryIds);
            Features = new PickerField("Features", database.Features, game.FeatureIds);
            Tags = new PickerField("Tags", database.Tags, game.TagIds);
            Series = new PickerField("Series", database.Series, game.SeriesIds);
            AgeRatings = new PickerField("Age Rating", database.AgeRatings, game.AgeRatingIds);
            Regions = new PickerField("Region", database.Regions, game.RegionIds);
            Source = new PickerField("Source", database.Sources, game.SourceId == Guid.Empty ? null : new[] { game.SourceId }, single: true);
            CompletionStatus = new PickerField("Completion Status", database.CompletionStatuses,
                game.CompletionStatusId == Guid.Empty ? null : new[] { game.CompletionStatusId }, single: true);

            // Advanced
            lastActivity = game.LastActivity;
            playtime = game.Playtime.ToString();
            playCount = game.PlayCount.ToString();
            version = game.Version;
            manual = game.Manual;
            hidden = game.Hidden;
            favorite = game.Favorite;
            enableSystemHdr = game.EnableSystemHdr;
            gamescopeChoice = Playnite.Linux.Gamescope.GetGameChoice(Playnite.Linux.Gamescope.Settings, game.Id) switch { true => 1, false => 2, _ => 0 };
            added = game.Added;
            ModifiedText = game.Modified?.ToString("d") ?? string.Empty;
            GameIdText = game.GameId ?? string.Empty;
            DatabaseIdText = game.Id.ToString();
            notes = game.Notes;

            // Media
            string Full(string dbPath) => dbPath.IsNullOrEmpty() ? null : (Path.IsPathRooted(dbPath) ? dbPath : database.GetFullFilePath(dbPath));
            Icon = new ImageSlot("Icon", Full(game.Icon), 64);
            Cover = new ImageSlot("Cover Image", Full(game.CoverImage), 300);
            Background = new ImageSlot("Background Image", Full(game.BackgroundImage), 600);
            FilesFolder = database.GetFileStoragePath(game.Id);

            // Links, installation, actions, scripts
            foreach (var link in game.Links ?? Enumerable.Empty<Link>())
            {
                Links.Add(new LinkRow { Name = link.Name, Url = link.Url });
            }

            isInstalled = originalInstalled = game.IsInstalled;
            installDirectory = game.InstallDirectory;
            overrideInstallState = game.OverrideInstallState;
            installSize = game.InstallSize?.ToString();
            foreach (var rom in game.Roms ?? Enumerable.Empty<GameRom>())
            {
                Roms.Add(new RomRow { Name = rom.Name, Path = rom.Path });
            }

            includeLibraryPluginAction = game.IncludeLibraryPluginAction;
            emulators = database.Emulators.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            foreach (var action in game.GameActions ?? Enumerable.Empty<GameAction>())
            {
                Actions.Add(new ActionRow(action.GetClone(), emulators));
            }

            preScript = game.PreScript;
            gameStartedScript = game.GameStartedScript;
            postScript = game.PostScript;
            useGlobalPreScript = game.UseGlobalPreScript;
            useGlobalGameStartedScript = game.UseGlobalGameStartedScript;
            useGlobalPostScript = game.UseGlobalPostScript;
        }

        /// <summary>Set for games imported from a library (Steam, Lutris...).</summary>
        public string LibraryName { get; }
        public bool IsLibraryGame => LibraryName != null;
        public string LibraryText => LibraryName ?? "Playnite";

        // General
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanSave))]
        private string name;

        [ObservableProperty]
        private string sortingName;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanSave), nameof(ReleaseDateError))]
        private string releaseDate;

        [ObservableProperty]
        private string description;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanSave))]
        private string userScore;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanSave))]
        private string criticScore;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanSave))]
        private string communityScore;

        public PickerField Platforms { get; }
        public PickerField Genres { get; }
        public PickerField Developers { get; }
        public PickerField Publishers { get; }
        public PickerField Categories { get; }
        public PickerField Features { get; }
        public PickerField Tags { get; }
        public PickerField Series { get; }
        public PickerField AgeRatings { get; }
        public PickerField Regions { get; }
        public PickerField Source { get; }
        public PickerField CompletionStatus { get; }

        public bool ReleaseDateError => !ReleaseDate.IsNullOrWhiteSpace() && !Playnite.SDK.Models.ReleaseDate.TryDeserialize(ReleaseDate.Trim(), out _);

        // Advanced
        [ObservableProperty]
        private DateTime? lastActivity;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(PlaytimeText), nameof(CanSave))]
        private string playtime;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanSave))]
        private string playCount;

        [ObservableProperty]
        private string version;

        [ObservableProperty]
        private string manual;

        [ObservableProperty]
        private bool hidden;

        [ObservableProperty]
        private bool favorite;

        [ObservableProperty]
        private bool enableSystemHdr;

        /// <summary>Gamescope for this game: 0 follows Settings › Gamescope, 1 always, 2 never.</summary>
        [ObservableProperty]
        private int gamescopeChoice;

        public string[] GamescopeChoices { get; } =
        {
            Playnite.Linux.Gamescope.Settings?.RunGamesInGamescope == true ? "As in Settings (on)" : "As in Settings (off)",
            "Always",
            "Never"
        };

        [ObservableProperty]
        private DateTime? added;

        [ObservableProperty]
        private string notes;

        public string ModifiedText { get; }
        public string GameIdText { get; }
        public string DatabaseIdText { get; }

        /// <summary>Upstream shows seconds under a minute ("6 seconds").</summary>
        public string PlaytimeText
        {
            get
            {
                if (!ulong.TryParse(Playtime, out var seconds))
                {
                    return string.Empty;
                }

                return seconds < 60 ? $"{seconds} seconds" : GameViewModel.FormatPlaytime(seconds);
            }
        }

        // Media
        public ImageSlot Icon { get; }
        public ImageSlot Cover { get; }
        public ImageSlot Background { get; }
        public string FilesFolder { get; }

        // Links
        public ObservableCollection<LinkRow> Links { get; } = new();

        // Installation
        [ObservableProperty]
        private bool isInstalled;

        [ObservableProperty]
        private string installDirectory;

        [ObservableProperty]
        private bool overrideInstallState;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(InstallSizeText), nameof(CanSave))]
        private string installSize;

        public string InstallSizeText => ulong.TryParse(InstallSize, out var size) && size > 0 ? GameViewModel.FormatSize(size) : string.Empty;

        public ObservableCollection<RomRow> Roms { get; } = new();

        // Actions
        [ObservableProperty]
        private bool includeLibraryPluginAction;

        public ObservableCollection<ActionRow> Actions { get; } = new();

        // Scripts
        [ObservableProperty]
        private string preScript;

        [ObservableProperty]
        private string gameStartedScript;

        [ObservableProperty]
        private string postScript;

        [ObservableProperty]
        private bool useGlobalPreScript;

        [ObservableProperty]
        private bool useGlobalGameStartedScript;

        [ObservableProperty]
        private bool useGlobalPostScript;

        [ObservableProperty]
        private string statusText;

        [ObservableProperty]
        private bool isDownloading;

        public bool CanSave => !Name.IsNullOrWhiteSpace() && !ReleaseDateError
            && IsNumberOrEmpty(UserScore, 100) && IsNumberOrEmpty(CriticScore, 100) && IsNumberOrEmpty(CommunityScore, 100)
            && IsNumberOrEmpty(Playtime) && IsNumberOrEmpty(PlayCount) && IsNumberOrEmpty(InstallSize);

        private static bool IsNumberOrEmpty(string text, ulong max = ulong.MaxValue) =>
            text.IsNullOrWhiteSpace() || (ulong.TryParse(text.Trim(), out var value) && value <= max);

        // Lists
        public void AddLink() => Links.Add(new LinkRow { Name = "Website", Url = "https://" });

        public void AddRom() => Roms.Add(new RomRow());

        public void AddAction() => Actions.Add(new ActionRow(new GameAction
        {
            Name = Actions.Count == 0 ? "Play" : "Action",
            Type = GameActionType.File,
            IsPlayAction = Actions.Count == 0
        }, emulators));

        private readonly List<Emulator> emulators;

        public static void Move<T>(ObservableCollection<T> list, T item, int offset)
        {
            var index = list.IndexOf(item);
            var target = index + offset;
            if (index >= 0 && target >= 0 && target < list.Count)
            {
                list.Move(index, target);
            }
        }

        /// <summary>A game like the one being edited, for matching at a metadata source.</summary>
        public Game ProbeGame()
        {
            var probe = database.Games[gameId]?.GetClone() ?? new Game(Name);
            probe.Name = Name;
            return probe;
        }

        /// <summary>
        /// Upstream's "load new metadata": the downloaded values for every field the source has.
        /// Empty or equal fields are just filled; fields that already hold something different
        /// are returned as conflicts for the comparison window (both images downloaded first).
        /// </summary>
        public async Task<List<MetadataChange>> PrepareChanges(Playnite.Metadata.FetchedMetadata data, Playnite.Metadata.MetadataUpdater updater,
            CancellationToken cancelToken = default)
        {
            var changes = new List<MetadataChange>();
            static string Join(IEnumerable<string> names) => string.Join(", ", names);
            static bool SameNames(IEnumerable<string> a, IEnumerable<string> b) =>
                new HashSet<string>(a, StringComparer.OrdinalIgnoreCase).SetEquals(b);

            void Text(string title, string current, string value, Action<string> set)
            {
                if (value.IsNullOrWhiteSpace())
                {
                    return;
                }

                value = value.Trim();
                if (string.Equals(current?.Trim(), value, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                changes.Add(new MetadataChange(title, current, value, () => set(value), current.IsNullOrWhiteSpace()));
            }

            void Names(PickerField field, IEnumerable<string> values) =>
                Values(field, values?.Select(a => (a, (MetadataProperty)null)));

            void Values(PickerField field, IEnumerable<(string Name, MetadataProperty Property)> values)
            {
                var list = values?.Where(a => !a.Name.IsNullOrWhiteSpace())
                    .GroupBy(a => a.Name.Trim(), StringComparer.OrdinalIgnoreCase).Select(a => a.First()).ToList();
                if (list == null || list.Count == 0 || SameNames(field.CheckedNames, list.Select(a => a.Name.Trim())))
                {
                    return;
                }

                changes.Add(new MetadataChange(field.Title, Join(field.CheckedNames), Join(list.Select(a => a.Name.Trim())),
                    () => field.SetValues(list), !field.HasValue));
            }

            Text("Name", Name, data.Name, v => Name = v);
            Text("Description", Description, data.Description, v => Description = v);
            // Sources list every platform a game was released on: offer only the one this copy runs on, and
            // nothing when the current platforms are among the source's.
            var foundPlatforms = data.Platforms ?? new List<MetadataProperty>();
            var currentPlatforms = Platforms.CheckedNames.ToList();
            if (currentPlatforms.Count == 0 || !currentPlatforms.All(name => foundPlatforms.Any(p =>
                string.Equals(Playnite.Metadata.MetadataIds.NameOf(p), name, StringComparison.OrdinalIgnoreCase))))
            {
                var hintActions = Actions.Select(a => new GameAction
                {
                    Type = a.Type,
                    Path = a.Path,
                    EmulatorId = a.SelectedEmulator?.Id ?? Guid.Empty,
                    EmulatorProfileId = a.SelectedProfile?.Id
                });
                var hint = Playnite.Metadata.MetadataIds.HintFor(database.Games[gameId]?.PluginId ?? Guid.Empty, hintActions, database);
                Values(Platforms, Playnite.Metadata.MetadataIds.ChoosePlatforms(foundPlatforms, hint).Select(a => (Playnite.Metadata.MetadataIds.NameOf(a), a)));
            }
            Names(Genres, data.Genres);
            Names(Developers, data.Developers);
            Names(Publishers, data.Publishers);
            Names(Features, data.Features);
            Names(Tags, data.Tags);
            Names(Series, data.Series);
            Names(AgeRatings, data.AgeRatings);
            if (data.Regions?.Count == 1)
            {
                // Several regions are the game's release regions, not this copy's.
                Values(Regions, data.Regions.Select(a => (Playnite.Metadata.MetadataIds.NameOf(a, region: true), a)));
            }
            Text("Release Date", ReleaseDate, data.ReleaseDate?.Serialize(), v => ReleaseDate = v);
            Text("Critic Score", CriticScore, data.CriticScore?.ToString(), v => CriticScore = v);
            Text("Community Score", CommunityScore, data.CommunityScore?.ToString(), v => CommunityScore = v);

            var newLinks = data.Links?.Where(a => !a.Url.IsNullOrWhiteSpace()).ToList() ?? new List<Link>();
            var currentUrls = Links.Select(a => a.Url?.Trim().TrimEnd('/')).ToList();
            if (newLinks.Count > 0 && !new HashSet<string>(currentUrls, StringComparer.OrdinalIgnoreCase).IsSupersetOf(newLinks.Select(a => a.Url.Trim().TrimEnd('/'))))
            {
                changes.Add(new MetadataChange("Links", Join(Links.Select(a => a.Name)), Join(newLinks.Select(a => a.Name)), () =>
                {
                    Links.Clear();
                    foreach (var link in newLinks)
                    {
                        Links.Add(new LinkRow { Name = link.Name, Url = link.Url });
                    }
                }, Links.Count == 0));
            }

            async Task Image(ImageSlot slot, List<string> urls)
            {
                foreach (var url in urls ?? new List<string>())
                {
                    cancelToken.ThrowIfCancellationRequested();
                    string file;
                    try
                    {
                        file = await Task.Run(() => DownloadToTemp(updater, url), cancelToken);
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        continue;
                    }

                    if (file != null)
                    {
                        var change = new MetadataChange(slot.Title, slot.IsEmpty ? null : "Current image", "Downloaded image", () => slot.SetFile(file), slot.IsEmpty)
                        {
                            CurrentImage = slot.IsEmpty ? null : slot.Preview,
                            NewImage = await Services.ImageLoader.LoadAsync(file, 300)
                        };
                        changes.Add(change);
                        return;
                    }
                }
            }

            await Image(Cover, data.CoverUrls);
            await Image(Background, data.BackgroundUrls);
            await Image(Icon, data.IconUrls);
            return changes;
        }

        /// <summary>Puts the chosen values in the form (nothing is saved until Save).</summary>
        public void ApplyChanges(IEnumerable<MetadataChange> changes)
        {
            var applied = new List<string>();
            foreach (var change in changes.Where(a => a.UseNew))
            {
                change.Apply();
                applied.Add(change.Title);
            }

            StatusText = applied.Count == 0
                ? "Nothing changed."
                : $"Filled in: {string.Join(", ", applied)}. Save to keep it.";
        }

        /// <summary>Downloads an image to a temporary file (the Media tab's "from URL").</summary>
        public static string DownloadToTemp(Playnite.Metadata.MetadataUpdater updater, string url)
        {
            var bytes = updater?.GetBytes(url) ?? Playnite.Metadata.MetadataUpdater.DownloadBytes(url);
            if (bytes == null || bytes.Length == 0)
            {
                return null;
            }

            var extension = Path.GetExtension(new Uri(url).AbsolutePath);
            if (extension.IsNullOrEmpty() || extension.Length > 5)
            {
                extension = ".jpg";
            }

            var path = Path.Combine(Path.GetTempPath(), $"playnite-edit-{Guid.NewGuid():N}{extension}");
            File.WriteAllBytes(path, bytes);
            return path;
        }

        public void Save()
        {
            var game = database.Games[gameId] ?? throw new InvalidOperationException("The game was removed.");
            string Text(string value) => value.IsNullOrWhiteSpace() ? null : value.Trim();
            int? Int(string value) => int.TryParse(value?.Trim(), out var number) ? number : null;
            ulong ULong(string value) => ulong.TryParse(value?.Trim(), out var number) ? number : 0;

            // General
            game.Name = Name.Trim();
            game.SortingName = Text(SortingName);
            game.ReleaseDate = ReleaseDate.IsNullOrWhiteSpace() ? null : Playnite.SDK.Models.ReleaseDate.Deserialize(ReleaseDate.Trim());
            game.Description = Text(Description);
            game.UserScore = Int(UserScore);
            game.CriticScore = Int(CriticScore);
            game.CommunityScore = Int(CommunityScore);
            game.PlatformIds = Platforms.Resolve((PickItem item) => (item.Property != null ? database.Platforms.Add(item.Property) : database.Platforms.Add(item.Name)).Id);
            game.GenreIds = Genres.Resolve(n => database.Genres.Add(n).Id);
            game.DeveloperIds = Developers.Resolve(n => database.Companies.Add(n).Id);
            game.PublisherIds = Publishers.Resolve(n => database.Companies.Add(n).Id);
            game.CategoryIds = Categories.Resolve(n => database.Categories.Add(n).Id);
            game.FeatureIds = Features.Resolve(n => database.Features.Add(n).Id);
            game.TagIds = Tags.Resolve(n => database.Tags.Add(n).Id);
            game.SeriesIds = Series.Resolve(n => database.Series.Add(n).Id);
            game.AgeRatingIds = AgeRatings.Resolve(n => database.AgeRatings.Add(n).Id);
            game.RegionIds = Regions.Resolve((PickItem item) => (item.Property != null ? database.Regions.Add(item.Property) : database.Regions.Add(item.Name)).Id);
            game.SourceId = Source.Resolve(n => database.Sources.Add(n).Id)?.First() ?? Guid.Empty;
            game.CompletionStatusId = CompletionStatus.Resolve(n => database.CompletionStatuses.Add(n).Id)?.First() ?? Guid.Empty;

            // Advanced
            game.LastActivity = LastActivity;
            game.Playtime = ULong(Playtime);
            game.PlayCount = ULong(PlayCount);
            game.Version = Text(Version);
            game.Manual = Text(Manual);
            game.Hidden = Hidden;
            game.Favorite = Favorite;
            game.EnableSystemHdr = EnableSystemHdr;
            if (Playnite.Linux.Gamescope.Settings is { } linux)
            {
                var games = new Dictionary<Guid, bool>(linux.GamescopeGames);
                games.Remove(game.Id);
                if (GamescopeChoice != 0)
                {
                    games[game.Id] = GamescopeChoice == 1;
                }

                linux.GamescopeGames = games;
            }
            game.Added = Added;
            game.Notes = Text(Notes);

            // Links
            var links = Links.Where(a => !a.Url.IsNullOrWhiteSpace()).Select(a => new Link(Text(a.Name) ?? a.Url.Trim(), a.Url.Trim())).ToList();
            game.Links = links.Count == 0 ? null : new ObservableCollection<Link>(links);

            // Installation
            game.InstallDirectory = Text(InstallDirectory);
            game.OverrideInstallState = OverrideInstallState;
            if (IsInstalled != originalInstalled)
            {
                game.IsInstalled = IsInstalled;
                // Keeps library updates from flipping a deliberate change back.
                if (IsLibraryGame)
                {
                    game.OverrideInstallState = true;
                }
            }

            game.InstallSize = InstallSize.IsNullOrWhiteSpace() ? null : ULong(InstallSize);
            var roms = Roms.Where(a => !a.Path.IsNullOrWhiteSpace())
                .Select(a => new GameRom(Text(a.Name) ?? Path.GetFileNameWithoutExtension(a.Path.Trim()), a.Path.Trim())).ToList();
            game.Roms = roms.Count == 0 ? null : new ObservableCollection<GameRom>(roms);

            // Actions
            game.IncludeLibraryPluginAction = IncludeLibraryPluginAction;
            var actions = Actions.Select(a => a.ToAction()).ToList();
            game.GameActions = actions.Count == 0 ? null : new ObservableCollection<GameAction>(actions);

            // Scripts
            game.PreScript = Text(PreScript);
            game.GameStartedScript = Text(GameStartedScript);
            game.PostScript = Text(PostScript);
            game.UseGlobalPreScript = UseGlobalPreScript;
            game.UseGlobalGameStartedScript = UseGlobalGameStartedScript;
            game.UseGlobalPostScript = UseGlobalPostScript;

            // Media: new files are copied into the library; replaced ones are deleted after the update.
            var oldFiles = new List<string>();
            string SaveImage(ImageSlot slot, string current)
            {
                if (!slot.IsChanged)
                {
                    return current;
                }

                if (!current.IsNullOrEmpty())
                {
                    oldFiles.Add(current);
                }

                return slot.NewPath == null ? null : database.AddFile(slot.NewPath, game.Id, true, CancellationToken.None);
            }

            game.Icon = SaveImage(Icon, game.Icon);
            game.CoverImage = SaveImage(Cover, game.CoverImage);
            game.BackgroundImage = SaveImage(Background, game.BackgroundImage);

            database.Games.Update(game);
            foreach (var file in oldFiles.Where(a => a != game.Icon && a != game.CoverImage && a != game.BackgroundImage))
            {
                database.RemoveFile(file);
            }
        }
    }

    /// <summary>One field a metadata download would change (upstream's metadata comparison rows).</summary>
    public sealed partial class MetadataChange : ObservableObject
    {
        public MetadataChange(string title, string currentText, string newText, Action apply, bool isEmpty)
        {
            Title = title;
            CurrentText = currentText.IsNullOrWhiteSpace() ? "(empty)" : Shorten(currentText);
            NewText = Shorten(newText);
            Apply = apply;
            IsConflict = !isEmpty;
            useNew = true;
        }

        public string Title { get; }
        public string CurrentText { get; }
        public string NewText { get; }
        public Action Apply { get; }

        /// <summary>The field already holds a different value: the user chooses.</summary>
        public bool IsConflict { get; }

        public Bitmap CurrentImage { get; init; }
        public Bitmap NewImage { get; init; }
        public bool HasImages => NewImage != null;
        public bool HasText => NewImage == null;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(UseCurrent))]
        private bool useNew;

        public bool UseCurrent
        {
            get => !UseNew;
            set => UseNew = !value;
        }

        private static string Shorten(string text)
        {
            text = text?.Trim() ?? string.Empty;
            return text.Length > 400 ? text.Substring(0, 400) + "…" : text;
        }
    }
}
