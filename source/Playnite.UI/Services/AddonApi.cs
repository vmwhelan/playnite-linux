using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Playnite.API;
using Playnite.Database;
using Playnite.Emulators;
using Playnite.Linux.Addons;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using Playnite.UI.ViewModels;
using Playnite.UI.Views;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite.UI.Services
{
    /// <summary>What add-ons need from the windows: the app implements it.</summary>
    public interface IAddonUi
    {
        /// <summary>The window dialogs open over (desktop or fullscreen); null before one exists.</summary>
        Window CurrentWindow { get; }
        DesktopViewModel Desktop { get; }
        bool OpenPluginSettings(Guid pluginId);
        void OpenSearch(string text);
        bool? EditGames(List<Guid> ids);
        void ToggleFullscreen();
        void StartGame(Guid id, GameAction action);
        void InstallGame(Guid id);
        void UninstallGame(Guid id);
        List<GamepadController> GetControllers();
    }

    /// <summary>
    /// Upstream's IPlayniteAPI for add-ons, over this port's services. One per add-on, as upstream (the add-on's
    /// manifest is kept for logging). Web views aren't available (no embedded browser on Linux yet).
    /// </summary>
    public sealed class AddonApi : IPlayniteAPI
    {
        private readonly AddonHost host;

        public ExtensionManifest Manifest { get; }

        public AddonApi(AddonHost host, ExtensionManifest manifest)
        {
            this.host = host;
            Manifest = manifest;
        }

        public IMainViewAPI MainView => host.MainView;
        public IGameDatabaseAPI Database => host.DatabaseApi;
        public IDialogsFactory Dialogs => host.Dialogs;
        public IPlaynitePathsAPI Paths => host.Paths;
        public INotificationsAPI Notifications => host.Notifications;
        public IPlayniteInfoAPI ApplicationInfo => host.Info;
        public IWebViewFactory WebViews => host.WebViews;
        public Playnite.SDK.IResourceProvider Resources => host.Resources;
        public IUriHandlerAPI UriHandler => host.UriHandler;
        public IPlayniteSettingsAPI ApplicationSettings => host.SettingsApi;
        public IAddons Addons => host;
        public IEmulationAPI Emulation => host.Emulation;

        public string ExpandGameVariables(Game game, string inputString) => game == null ? inputString : game.ExpandVariables(inputString);

        public string ExpandGameVariables(Game game, string inputString, string emulatorDir) =>
            game == null ? inputString : game.ExpandVariables(inputString, false, emulatorDir);

        public GameAction ExpandGameVariables(Game game, GameAction action) => action?.ExpandVariables(game);

        public void StartGame(Guid gameId) => host.Ui?.StartGame(gameId, null);

        public void StartGameAction(Guid gameId, GameAction action) => host.Ui?.StartGame(gameId, action);

        public void InstallGame(Guid gameId) => host.Ui?.InstallGame(gameId);

        public void UninstallGame(Guid gameId) => host.Ui?.UninstallGame(gameId);

        public void AddCustomElementSupport(Plugin source, AddCustomElementSupportArgs args) =>
            host.Log.Info($"{Manifest.Name} asked for custom theme elements; this port's themes don't use them.");

        public void AddSettingsSupport(Plugin source, AddSettingsSupportArgs args) =>
            host.Log.Info($"{Manifest.Name} asked for theme settings support; this port's themes don't use it.");

        public void AddConvertersSupport(Plugin source, AddConvertersSupportArgs args) =>
            host.Log.Info($"{Manifest.Name} asked for theme converters; this port's themes don't use them.");

        public List<GamepadController> GetConnectedControllers() => host.Ui?.GetControllers() ?? new List<GamepadController>();

        public IReadOnlyList<IGamepad> GetConnectedControllers2() => Array.Empty<IGamepad>();
    }

    /// <summary>Upstream's main view API, over the library view model.</summary>
    public sealed class AddonMainView : IMainViewAPI
    {
        private readonly AddonHost host;
        private LibraryViewModel Library => host.Library;

        public AddonMainView(AddonHost host)
        {
            this.host = host;
        }

        public DesktopView ActiveDesktopView
        {
            get => host.Ui?.Desktop?.ViewType ?? DesktopView.Details;
            set
            {
                if (host.Ui?.Desktop is DesktopViewModel desktop)
                {
                    desktop.ViewType = value;
                }
            }
        }

        public FullscreenView ActiveFullscreenView => FullscreenView.List;

        public SortOrder SortOrder => FilterPresets.ToSortOrder(Library?.Sort ?? LibrarySort.Name);

        public SortOrderDirection SortOrderDirection
        {
            get => Library?.SortDescending == true ? SortOrderDirection.Descending : SortOrderDirection.Ascending;
            set
            {
                if (Library != null)
                {
                    Library.SortDescending = value == SortOrderDirection.Descending;
                }
            }
        }

        public GroupableField Grouping
        {
            get => Library?.GroupBy ?? GroupableField.None;
            set
            {
                if (Library != null)
                {
                    Library.GroupBy = value;
                }
            }
        }

        public Dispatcher UIDispatcher => Dispatcher.UIThread;

        public IEnumerable<Game> SelectedGames => AddonHost.OnUi(() => Library?.ActionGames()?.Select(a => a.Game).ToList() ?? new List<Game>());

        public List<Game> FilteredGames => AddonHost.OnUi(() => Library?.Games.Select(a => a.Game).ToList() ?? new List<Game>());

        public bool OpenPluginSettings(Guid pluginId) => AddonHost.OnUi(() => host.Ui?.OpenPluginSettings(pluginId) == true);

        public void SwitchToLibraryView() => AddonHost.OnUi(() =>
        {
            if (host.Ui?.Desktop is DesktopViewModel desktop)
            {
                desktop.IsStatisticsVisible = false;
            }
        });

        public void SelectGame(Guid gameId) => AddonHost.OnUi(() =>
        {
            var game = host.FindGame(gameId);
            if (game != null)
            {
                Library.Reveal(game);
            }
        });

        public void SelectGames(IEnumerable<Guid> gameIds) => AddonHost.OnUi(() =>
        {
            var games = gameIds?.Select(id => host.FindGame(id)).Where(a => a != null).ToList() ?? new List<GameViewModel>();
            if (games.Count > 0)
            {
                Library.Reveal(games[0]);
                Library.SelectedGames = games;
            }
        });

        public void ApplyFilterPreset(Guid filterId)
        {
            var preset = host.Database.FilterPresets[filterId];
            if (preset != null)
            {
                ApplyFilterPreset(preset);
            }
        }

        public void ApplyFilterPreset(FilterPreset preset) => AddonHost.OnUi(() =>
        {
            if (preset != null && host.Ui?.Desktop?.Presets is FilterPresets presets)
            {
                presets.Active = preset;
            }
        });

        public Guid GetActiveFilterPreset() => host.Ui?.Desktop?.Presets?.Active?.Id ?? Guid.Empty;

        public FilterPresetSettings GetCurrentFilterSettings() => AddonHost.OnUi(() => Library?.Filters.ToPresetSettings(Library.SearchText) ?? new FilterPresetSettings());

        public void OpenSearch(string searchTerm) => AddonHost.OnUi(() => host.Ui?.OpenSearch(searchTerm));

        public void OpenSearch(SearchContext context, string searchTerm) => OpenSearch(searchTerm);

        public bool? OpenEditDialog(Guid gameId) => OpenEditDialog(new List<Guid> { gameId });

        public bool? OpenEditDialog(List<Guid> gameIds) => AddonHost.OnUi(() => host.Ui?.EditGames(gameIds));

        public List<FilterPreset> GetSortedFilterPresets() => host.Database.GetSortedFilterPresets().ToList();

        public List<FilterPreset> GetSortedFilterFullscreenPresets() =>
            host.Database.GetSortedFilterPresets().Where(a => a.ShowInFullscreeQuickSelection).ToList();

        public void ToggleFullscreenView() => AddonHost.OnUi(() => host.Ui?.ToggleFullscreen());
    }

    /// <summary>
    /// Upstream's dialogs for add-ons. They're synchronous in the SDK: on the UI thread they wait in a nested
    /// message loop (as WPF's ShowDialog did), from other threads they block until the user answers.
    /// </summary>
    public sealed class AddonDialogs : IDialogsFactory
    {
        private readonly AddonHost host;

        public AddonDialogs(AddonHost host)
        {
            this.host = host;
        }

        private Window Owner => host.Ui?.CurrentWindow;

        /// <summary>Runs an async dialog and waits for it, without blocking the UI thread's own work.</summary>
        public static T Wait<T>(Func<Task<T>> show)
        {
            if (!Dispatcher.UIThread.CheckAccess())
            {
                return Dispatcher.UIThread.InvokeAsync(show).GetAwaiter().GetResult();
            }

            var task = show();
            if (!task.IsCompleted)
            {
                using var done = new CancellationTokenSource();
                task.ContinueWith(_ => done.Cancel(), TaskScheduler.Default);
                Dispatcher.UIThread.MainLoop(done.Token);
            }

            return task.GetAwaiter().GetResult();
        }

        private static readonly Dictionary<MessageBoxButton, (string label, MessageBoxResult result)[]> ButtonSets = new()
        {
            [MessageBoxButton.OK] = new[] { ("OK", MessageBoxResult.OK) },
            [MessageBoxButton.OKCancel] = new[] { ("OK", MessageBoxResult.OK), ("Cancel", MessageBoxResult.Cancel) },
            [MessageBoxButton.YesNo] = new[] { ("Yes", MessageBoxResult.Yes), ("No", MessageBoxResult.No) },
            [MessageBoxButton.YesNoCancel] = new[] { ("Yes", MessageBoxResult.Yes), ("No", MessageBoxResult.No), ("Cancel", MessageBoxResult.Cancel) },
        };

        public MessageBoxResult ShowMessage(string messageBoxText, string caption, MessageBoxButton button, MessageBoxImage icon)
        {
            var owner = Owner;
            if (owner == null)
            {
                host.Log.Warn($"Add-on message with no window to show it over: {caption}: {messageBoxText}");
                return MessageBoxResult.None;
            }

            var set = ButtonSets.TryGetValue(button, out var buttons) ? buttons : ButtonSets[MessageBoxButton.OK];
            var index = Wait(() => MessageDialog.Show(owner, caption ?? "Playnite", messageBoxText ?? string.Empty, set.Select(a => a.label).ToArray()));
            return index >= 0 && index < set.Length ? set[index].result : (button == MessageBoxButton.OK ? MessageBoxResult.OK : MessageBoxResult.Cancel);
        }

        public MessageBoxResult ShowMessage(string messageBoxText, string caption, MessageBoxButton button) => ShowMessage(messageBoxText, caption, button, MessageBoxImage.None);

        public MessageBoxResult ShowMessage(string messageBoxText, string caption) => ShowMessage(messageBoxText, caption, MessageBoxButton.OK);

        public MessageBoxResult ShowMessage(string messageBoxText) => ShowMessage(messageBoxText, "Playnite");

        public MessageBoxResult ShowErrorMessage(string messageBoxText) => ShowErrorMessage(messageBoxText, "Error");

        public MessageBoxResult ShowErrorMessage(string messageBoxText, string caption) => ShowMessage(messageBoxText, caption, MessageBoxButton.OK, MessageBoxImage.Error);

        public MessageBoxOption ShowMessage(string messageBoxText, string caption, MessageBoxImage icon, List<MessageBoxOption> options)
        {
            var owner = Owner;
            if (owner == null || options == null || options.Count == 0)
            {
                return null;
            }

            var index = Wait(() => MessageDialog.Show(owner, caption ?? "Playnite", messageBoxText ?? string.Empty, options.Select(a => a.Title).ToArray()));
            return index >= 0 && index < options.Count ? options[index] : options.FirstOrDefault(a => a.IsCancel);
        }

        public StringSelectionDialogResult SelectString(string messageBoxText, string caption, string defaultInput) =>
            SelectString(messageBoxText, caption, defaultInput, null);

        public StringSelectionDialogResult SelectString(string messageBoxText, string caption, string defaultInput, List<MessageBoxToggle> options)
        {
            var owner = Owner;
            if (owner == null)
            {
                return new StringSelectionDialogResult(false, null);
            }

            var toggles = options?.Select(a => new TextPrompt.Toggle(a.Title, a.Selected)).ToArray() ?? Array.Empty<TextPrompt.Toggle>();
            var text = Wait(() => TextPrompt.Show(owner, caption, messageBoxText, defaultInput, toggles));
            for (var i = 0; i < toggles.Length; i++)
            {
                options[i].Selected = toggles[i].Value;
            }

            return new StringSelectionDialogResult(text != null, text);
        }

        public void ShowSelectableString(string messageBoxText, string caption, string defaultInput)
        {
            var owner = Owner;
            if (owner != null)
            {
                Wait(() => TextPrompt.Show(owner, caption, messageBoxText, defaultInput));
            }
        }

        private static List<FilePickerFileType> ParseFilter(string filter)
        {
            // Upstream's WPF filter: "Name|*.a;*.b|Other|*.c".
            var types = new List<FilePickerFileType>();
            var parts = (filter ?? string.Empty).Split('|');
            for (var i = 0; i + 1 < parts.Length; i += 2)
            {
                types.Add(new FilePickerFileType(parts[i]) { Patterns = parts[i + 1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) });
            }

            return types;
        }

        private async Task<IStorageFolder> Folder(Window owner, string dir) =>
            string.IsNullOrEmpty(dir) ? null : await owner.StorageProvider.TryGetFolderFromPathAsync(dir);

        public string SelectFolder() => SelectFolder(null);

        public string SelectFolder(string initialDir)
        {
            var owner = Owner;
            return owner == null ? null : Wait(async () =>
            {
                var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { SuggestedStartLocation = await Folder(owner, initialDir) });
                return folders.FirstOrDefault()?.TryGetLocalPath();
            });
        }

        public string SelectFile(string filter) => SelectFile(filter, null);

        public string SelectFile(string filter, string initialDir) => PickFiles(filter, initialDir, false)?.FirstOrDefault();

        public List<string> SelectFiles(string filter) => SelectFiles(filter, null);

        public List<string> SelectFiles(string filter, string initialDir) => PickFiles(filter, initialDir, true);

        private List<string> PickFiles(string filter, string initialDir, bool many)
        {
            var owner = Owner;
            return owner == null ? null : Wait(async () =>
            {
                var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    AllowMultiple = many,
                    FileTypeFilter = ParseFilter(filter),
                    SuggestedStartLocation = await Folder(owner, initialDir)
                });
                var paths = files.Select(a => a.TryGetLocalPath()).Where(a => a != null).ToList();
                return paths.Count == 0 ? null : paths;
            });
        }

        public string SelectIconFile() => SelectIconFile(null);

        public string SelectIconFile(string initialDir) => SelectFile("Icons|*.png;*.ico;*.svg;*.jpg;*.jpeg;*.bmp;*.webp|All files|*", initialDir);

        public string SelectImagefile() => SelectImagefile(null);

        public string SelectImagefile(string initialDir) => SelectFile("Images|*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.gif|All files|*", initialDir);

        public string SaveFile(string filter) => SaveFile(filter, true, null);

        public string SaveFile(string filter, string initialDir) => SaveFile(filter, true, initialDir);

        public string SaveFile(string filter, bool promptOverwrite) => SaveFile(filter, promptOverwrite, null);

        public string SaveFile(string filter, bool promptOverwrite, string initialDir)
        {
            var owner = Owner;
            return owner == null ? null : Wait(async () =>
            {
                var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    FileTypeChoices = ParseFilter(filter),
                    ShowOverwritePrompt = promptOverwrite,
                    SuggestedStartLocation = await Folder(owner, initialDir)
                });
                return file?.TryGetLocalPath();
            });
        }

        public ImageFileOption ChooseImageFile(List<ImageFileOption> files, string caption = null, double itemWidth = 240, double itemHeight = 180)
        {
            var picked = ChooseItemWithSearch(files?.Cast<GenericItemOption>().ToList(), null, null, caption ?? "Choose an image");
            return picked as ImageFileOption;
        }

        public GenericItemOption ChooseItemWithSearch(List<GenericItemOption> items, Func<string, List<GenericItemOption>> searchFunction, string defaultSearch = null, string caption = null)
        {
            var owner = Owner;
            return owner == null ? null : Wait(() => ItemPicker.Show(owner, caption ?? "Choose", items ?? new List<GenericItemOption>(), searchFunction, defaultSearch));
        }

        public GlobalProgressResult ActivateGlobalProgress(Action<GlobalProgressActionArgs> progresAction, GlobalProgressOptions progressOptions) =>
            ActivateGlobalProgress(args =>
            {
                progresAction(args);
                return Task.CompletedTask;
            }, progressOptions);

        public GlobalProgressResult ActivateGlobalProgress(Func<GlobalProgressActionArgs, Task> progresAction, GlobalProgressOptions progressOptions)
        {
            var owner = Owner;
            return Wait(() => ProgressDialog.Run(owner, progresAction, progressOptions ?? new GlobalProgressOptions(string.Empty)));
        }

        public Window CreateWindow(WindowCreationOptions options)
        {
            var window = new Window
            {
                Width = 800,
                Height = 600,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                CanMinimize = options?.ShowMinimizeButton ?? true,
                CanMaximize = options?.ShowMaximizeButton ?? true,
            };
            window.Classes.Add("addon");
            window.Bind(Window.BackgroundProperty, window.GetResourceObservable("PnPanel"));
            return window;
        }

        public Window GetCurrentAppWindow() => Owner;
    }

    /// <summary>No embedded browser on Linux yet: add-ons that need one (logins) get a clear error.</summary>
    public sealed class NoWebViews : IWebViewFactory
    {
        private static NotSupportedException Error() =>
            new("Web views aren't available in Playnite for Linux yet, so this add-on can't open a web page inside Playnite.");

        public IWebView CreateOffscreenView() => throw Error();
        public IWebView CreateOffscreenView(WebViewSettings settings) => throw Error();
        public IWebView CreateView(int width, int height) => throw Error();
        public IWebView CreateView(int width, int height, Color background) => throw Error();
        public IWebView CreateView(WebViewSettings settings) => throw Error();
    }
}
