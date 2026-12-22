using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Playnite.Common;
using Playnite.SDK;
using Playnite.SDK.Events;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;
using RelayCommand = CommunityToolkit.Mvvm.Input.RelayCommand;

namespace Playnite.UI.ViewModels
{
    public record FullscreenMenuItem(string Title, IRelayCommand Command, string Icon = null)
    {
        public bool HasIcon => !Icon.IsNullOrEmpty();
    }

    public static class FullscreenConverters
    {
        /// <summary>"Darken not-installed games" on: the dark layer shows.</summary>
        public static readonly Avalonia.Data.Converters.FuncValueConverter<bool, double> DarkenOpacity = new(on => on ? 1 : 0);

        public static readonly Avalonia.Data.Converters.FuncMultiValueConverter<object, bool> IsSame =
            new(values => { var list = values.ToList(); return list.Count == 2 && list[0] != null && ReferenceEquals(list[0], list[1]); });

        public static readonly Avalonia.Data.Converters.FuncMultiValueConverter<object, Avalonia.Media.FontWeight> SelectedWeight =
            new(values => { var list = values.ToList(); return list.Count == 2 && list[0] != null && ReferenceEquals(list[0], list[1]) ? Avalonia.Media.FontWeight.SemiBold : Avalonia.Media.FontWeight.Normal; });
    }

    /// <summary>A quick filter in the header, like upstream's default filter presets.</summary>
    public record FullscreenPreset(string Name, Action<LibraryViewModel> Apply);

    /// <summary>What covers the game grid in fullscreen mode.</summary>
    public enum FullscreenOverlay
    {
        None,
        Details,
        GameMenu,
        MainMenu,
        Filters,
        Search,
        Settings,
        Notifications
    }

    /// <summary>
    /// Fullscreen mode, modeled on upstream's default fullscreen theme: filter presets on top,
    /// a grid of large tiles, button prompts below, and overlays for game details, the game
    /// menu, the main menu, filters, search and settings. Controller mapping follows upstream's
    /// fullscreen mode: A details, X play/install, Start game options, Y search, Back/View main
    /// menu, right stick click filters, left stick click filter presets, LB/RB previous/next
    /// preset, B back. Additions: Guide also opens the main menu, LT/RT page through the grid.
    /// </summary>
    public partial class FullscreenViewModel : ObservableObject, IDisposable
    {
        private readonly IAppShell shell;
        private readonly PlayniteSettings appSettings;

        public LibraryViewModel Library { get; }
        public ObservableTime Clock { get; } = new ObservableTime();
        public ObservablePowerStatus Power { get; } = new ObservablePowerStatus();
        public IReadOnlyList<FullscreenMenuItem> MenuItems { get; }
        public IReadOnlyList<FullscreenPreset> Presets { get; }
        public OnScreenKeyboard Keyboard { get; } = new OnScreenKeyboard();

        /// <summary>Tiles per row; the view sets it from what fits, as upstream's tile panel does.</summary>
        [ObservableProperty]
        private int columns = 4;

        /// <summary>Cover shape (Settings › Appearance › Grid View), used for the tiles too, as upstream does.</summary>
        public double CoverAspect => appSettings == null ? 0.75 :
            Math.Max(1, appSettings.GridItemWidthRatio) / (double)Math.Max(1, appSettings.GridItemHeightRatio);
        public int Rows => Math.Clamp(appSettings?.Fullscreen.Rows ?? 2, 1, 5);
        public bool ShowGameTitles => appSettings?.Fullscreen.ShowGameTitles ?? false;
        public bool ShowClock => appSettings?.Fullscreen.ShowClock ?? true;
        public bool ShowBattery => (appSettings?.Fullscreen.ShowBattery ?? false) && Power.IsBatteryAvailable;
        public bool ShowBackground => appSettings?.Fullscreen.EnableMainBackgroundImage ?? true;
        public bool DarkenUninstalled => appSettings?.Fullscreen.DarkenUninstalledGamesGrid ?? false;

        /// <summary>Settings › Input › Swap A and B: confirm with B, go back with A.</summary>
        public bool SwapConfirmCancel => appSettings?.Fullscreen.SwapConfirmCancelButtons ?? false;
        public string ConfirmGlyph => SwapConfirmCancel ? "B" : "A";
        public string BackGlyph => SwapConfirmCancel ? "A" : "B";
        public string SelectBackHint => $"{ConfirmGlyph}  Select      {BackGlyph}  Back";
        public string ChangeDoneHint => $"◀ ▶  Change      {BackGlyph}  Done";
        public string KeyboardHint => $"{ConfirmGlyph}  Type      X  Delete      Y  Space      {BackGlyph}  Done      (or type on a keyboard)";

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsDetailsOpen), nameof(IsGameMenuOpen), nameof(IsMenuOpen), nameof(IsFiltersOpen),
            nameof(IsSearchOpen), nameof(IsSettingsOpen), nameof(IsListMenuOpen), nameof(ListMenuTitle), nameof(IsGridActive),
            nameof(IsNotificationsOpen))]
        private FullscreenOverlay overlay;

        [ObservableProperty]
        private FullscreenPreset selectedPreset;

        [ObservableProperty]
        private FullscreenMenuItem selectedMenuItem;

        [ObservableProperty]
        private IReadOnlyList<FullscreenMenuItem> listMenuItems = Array.Empty<FullscreenMenuItem>();

        [ObservableProperty]
        private SettingsViewModel settings;

        /// <summary>Rows of the settings or filters overlay (both are lists of choices).</summary>
        [ObservableProperty]
        private IReadOnlyList<ChoiceSetting> choiceItems = Array.Empty<ChoiceSetting>();

        [ObservableProperty]
        private ChoiceSetting selectedSetting;

        /// <summary>Tile size, set by the view from the space it has and Rows/Columns.</summary>
        [ObservableProperty]
        private double tileWidth = 220;

        [ObservableProperty]
        private double tileHeight = 310;

        /// <summary>Height of the cover inside a tile (the tile also holds spacing and the title).</summary>
        [ObservableProperty]
        private double coverHeight = 290;

        /// <summary>Centers the columns and leaves a quarter row above, as upstream's tile panel.</summary>
        [ObservableProperty]
        private Avalonia.Thickness gridPadding;

        /// <summary>Cover size on the details screen, set by the view (40% of the window height, cover-shaped).</summary>
        [ObservableProperty]
        private double detailsCoverHeight = 360;

        public double DetailsCoverWidth => Math.Round(DetailsCoverHeight * CoverAspect);

        partial void OnDetailsCoverHeightChanged(double value) => OnPropertyChanged(nameof(DetailsCoverWidth));

        public string FilterHint => $"{ConfirmGlyph}  Select      ▶  Games      {BackGlyph}  Back";

        public bool IsDetailsOpen => Overlay == FullscreenOverlay.Details;
        public bool IsGameMenuOpen => Overlay == FullscreenOverlay.GameMenu;
        public bool IsMenuOpen => Overlay == FullscreenOverlay.MainMenu;
        /// <summary>The filter sidebar has focus.</summary>
        public bool IsFiltersOpen => Overlay == FullscreenOverlay.Filters;

        /// <summary>
        /// The filter sidebar is shown. As upstream, it stays open while right moves focus to the
        /// grid, and left from the first column comes back to it.
        /// </summary>
        [ObservableProperty]
        private bool isFilterPanelOpen;
        public bool IsSearchOpen => Overlay == FullscreenOverlay.Search;
        public bool IsSettingsOpen => Overlay == FullscreenOverlay.Settings;
        public bool IsListMenuOpen => IsGameMenuOpen || IsMenuOpen;
        public bool IsChoiceListOpen => IsSettingsOpen;

        /// <summary>Upstream's notifications panel: the problems listed under the bell, until dismissed.</summary>
        public bool IsNotificationsOpen => Overlay == FullscreenOverlay.Notifications;
        public Playnite.UI.Services.NotificationsService Notifications => Library.Notifications;
        public string NotificationsHint => $"{ConfirmGlyph}  Open      X  Dismiss      Y  Dismiss all      {BackGlyph}  Back";

        [ObservableProperty]
        private Playnite.SDK.NotificationMessage selectedNotification;
        public bool IsGridActive => Overlay == FullscreenOverlay.None;
        public string ListMenuTitle => IsGameMenuOpen ? ListMenuHeader ?? Library.SelectedGame?.Name : "Menu";
        public string ChoiceListTitle => "Settings";

        /// <summary>Asks the view to scroll the game details text (+1 down, -1 up).</summary>
        public event Action<int> ScrollDetailsRequested;

        public FullscreenViewModel(LibraryViewModel library, IAppShell shell, PlayniteSettings appSettings = null)
        {
            Library = library;
            this.shell = shell;
            this.appSettings = appSettings;
            MenuItems = new List<FullscreenMenuItem>
            {
                new(ResourceProvider.GetString(LOC.SettingsLabel), new RelayCommand(OpenSettings)),
                new(ResourceProvider.GetString(LOC.MenuReloadLibrary), library.UpdateLibraryCommand),
                new("Pick a random game", new RelayCommand(PickRandomGame)),
                new(ResourceProvider.GetString(LOC.BackToDesktopMode), new RelayCommand(shell.SwitchToDesktop)),
                new(ResourceProvider.GetString(LOC.ExitAppLabel), new RelayCommand(shell.Exit)),
                new(ResourceProvider.GetString(LOC.MenuSuspendSystem), new RelayCommand(() => Computer.Sleep())),
                new(ResourceProvider.GetString(LOC.MenuRestartSystem), new RelayCommand(Computer.Restart)),
                new(ResourceProvider.GetString(LOC.MenuShutdownSystem), new RelayCommand(Computer.Shutdown)),
            };

            Presets = new List<FullscreenPreset>
            {
                // Upstream's default presets.
                new("All", l => Reset(l, LibrarySort.Name)),
                new("Favorites", l => { Reset(l, LibrarySort.Name); l.Filters.Favorites = true; }),
                new("Most Played", l => Reset(l, LibrarySort.Playtime)),
                new("Recently Played", l => { Reset(l, LibrarySort.LastPlayed); l.Filters.Installed = true; }),
            };

            // Desktop presets marked "show in fullscreen mode's quick selection", as upstream.
            foreach (var preset in Library.Database.GetSortedFilterPresets().Where(a => a.ShowInFullscreeQuickSelection))
            {
                ((List<FullscreenPreset>)Presets).Add(new(preset.Name, l =>
                {
                    Reset(l, preset.SortingOrder is Playnite.SDK.Models.SortOrder order && FilterPresets.ToLibrarySort(order) is LibrarySort sort ? sort : LibrarySort.Name);
                    if (preset.SortingOrderDirection is Playnite.SDK.Models.SortOrderDirection direction)
                    {
                        l.SortDescending = direction == Playnite.SDK.Models.SortOrderDirection.Descending;
                    }

                    l.SearchText = preset.Settings?.Name ?? string.Empty;
                    l.Filters.Apply(preset.Settings);
                }));
            }

            selectedPreset = Presets[0];
            Presets[0].Apply(Library);
            Keyboard.TextChanged += text => Library.SearchText = text;
        }

        private static void Reset(LibraryViewModel library, LibrarySort sort)
        {
            library.Filters.Clear();
            library.InstalledOnly = false;
            library.SearchText = string.Empty;
            library.Sort = sort;
        }

        partial void OnSelectedPresetChanged(FullscreenPreset value)
        {
            if (value != null)
            {
                value.Apply(Library);
                Keyboard.Text = string.Empty;
                Library.SelectedGame = Library.Games.FirstOrDefault();
            }
        }

        private void StepPreset(int direction)
        {
            var index = Presets.ToList().IndexOf(SelectedPreset);
            SelectedPreset = Presets[(index + direction + Presets.Count) % Presets.Count];
        }

        public void OpenSettings()
        {
            Settings = shell.CreateSettings();
            ChoiceItems = Settings.Items;
            SelectedSetting = ChoiceItems[0];
            Overlay = FullscreenOverlay.Settings;
            OnPropertyChanged(nameof(IsChoiceListOpen));
            OnPropertyChanged(nameof(ChoiceListTitle));
        }

        public void CloseSettings()
        {
            Settings?.Save();
            CloseOverlay();
            // Rows, columns and the rest may have changed.
            OnPropertyChanged(string.Empty);
        }

        // Filter sidebar (upstream's FiltersView): a stack of lists, submenus push onto it.
        private readonly Stack<(IReadOnlyList<FilterMenuItem> items, FilterMenuItem selected, string title)> filterStack = new();

        [ObservableProperty]
        private IReadOnlyList<FilterMenuItem> filterItems = Array.Empty<FilterMenuItem>();

        [ObservableProperty]
        private FilterMenuItem selectedFilterItem;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasFilterTitle))]
        private string filterTitle;

        public bool HasFilterTitle => !FilterTitle.IsNullOrEmpty();

        partial void OnSelectedFilterItemChanged(FilterMenuItem oldValue, FilterMenuItem newValue)
        {
            if (oldValue != null) oldValue.IsSelected = false;
            if (newValue != null) newValue.IsSelected = true;
        }

        public void OpenFilters() => OpenFilters(focusPresets: false);

        /// <param name="focusPresets">Start on the preset picker (left stick click, as upstream).</param>
        public void OpenFilters(bool focusPresets)
        {
            filterStack.Clear();
            FilterTitle = null;
            FilterItems = BuildFilterMenu();
            SelectedFilterItem = focusPresets ? FilterItems.Last() : FilterItems[0];
            Overlay = FullscreenOverlay.Filters;
            IsFilterPanelOpen = true;
            OnPropertyChanged(nameof(IsChoiceListOpen));
            OnPropertyChanged(nameof(ChoiceListTitle));
        }

        public void CloseFilters()
        {
            IsFilterPanelOpen = false;
            if (IsFiltersOpen)
            {
                CloseOverlay();
            }

            Library.SelectedGame ??= Library.Games.FirstOrDefault();
        }

        /// <summary>Moves focus from the sidebar to the grid, leaving the sidebar open.</summary>
        private void FocusGridFromFilters()
        {
            CloseOverlay();
            Library.SelectedGame ??= Library.Games.FirstOrDefault();
        }

        /// <summary>Moves focus back to the open sidebar (where it was).</summary>
        private void FocusFilters()
        {
            Overlay = FullscreenOverlay.Filters;
        }

        private IReadOnlyList<FilterMenuItem> BuildFilterMenu()
        {
            var filters = Library.Filters;
            var items = new List<FilterMenuItem>
            {
                new ActionMenuItem("Clear", () =>
                {
                    filters.Clear();
                    filters.MatchAll = false;
                    FilterItems = BuildFilterMenu();
                    SelectedFilterItem = FilterItems[0];
                }),
                new CheckMenuItem("Installed", () => filters.Installed, v => filters.Installed = v),
                new CheckMenuItem("Not installed", () => filters.NotInstalled, v => filters.NotInstalled = v),
                new CheckMenuItem("Favorite", () => filters.Favorites, v => filters.Favorites = v),
                new CheckMenuItem("Hidden", () => filters.Hidden, v => filters.Hidden = v),
                new CheckMenuItem("Match all filters", () => filters.MatchAll, v => filters.MatchAll = v),
            };

            FilterMenuItem GroupMenu(FilterGroup group, string label = null) =>
                new SubmenuItem(label ?? group.Title, () => group.Options
                    .Select(o => (FilterMenuItem)new CheckMenuItem($"{o.Name}  ({o.Count})", () => o.IsChecked, v => o.IsChecked = v))
                    .DefaultIfEmpty(new ActionMenuItem("Nothing to filter by", () => { }))
                    .ToList())
                {
                    Hint = group.IsActive ? $"{group.Options.Count(a => a.IsChecked)} selected" : null
                };

            var main = new[] { "Library", "Platform", "Category" };
            items.AddRange(filters.Groups.Where(g => main.Contains(g.Title)).Select(g => GroupMenu(g)));
            var additional = filters.Groups.Where(g => !main.Contains(g.Title)).ToList();
            items.Add(new SubmenuItem("Additional filters", () => additional.Select(g => GroupMenu(g)).ToList())
            {
                Hint = additional.Any(a => a.IsActive) ? "active" : null
            });

            items.Add(new PickMenuItem("Sort By",
                Library.SortOptions.Select(a => new SettingOption(LibrarySortNames.Converter.Convert(a, typeof(string), null, null) as string, a)).ToList(),
                () => Library.Sort, v => Library.Sort = (LibrarySort)v));
            items.Add(new PickMenuItem("Order",
                new[] { new SettingOption("Ascending", false), new SettingOption("Descending", true) },
                () => Library.SortDescending, v => Library.SortDescending = (bool)v) { Caption = null });
            items.Add(new PickMenuItem("Filter presets",
                Presets.Select(a => new SettingOption(a.Name, a)).ToList(),
                () => SelectedPreset, v =>
                {
                    SelectedPreset = (FullscreenPreset)v;
                    // The preset changed every filter: show them anew.
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        if (IsFiltersOpen && filterStack.Count == 0)
                        {
                            FilterItems = BuildFilterMenu();
                            SelectedFilterItem = FilterItems.Last();
                        }
                    });
                }));
            return items;
        }

        private bool HandleFilterMenu(ControllerInput input)
        {
            var items = FilterItems;
            var index = SelectedFilterItem == null ? 0 : items.ToList().IndexOf(SelectedFilterItem);
            switch (input)
            {
                case ControllerInput.DPadUp:
                    SelectedFilterItem = items[Math.Max(0, index - 1)];
                    return true;
                case ControllerInput.DPadDown:
                    SelectedFilterItem = items[Math.Min(items.Count - 1, index + 1)];
                    return true;
                case ControllerInput.DPadLeft:
                    // Pickers step back; A steps forward. Elsewhere left does nothing.
                    SelectedFilterItem?.Step(-1);
                    return true;
                case ControllerInput.DPadRight:
                    FocusGridFromFilters();
                    return true;
                case ControllerInput.A:
                    var children = SelectedFilterItem?.Activate();
                    if (children != null)
                    {
                        filterStack.Push((FilterItems, SelectedFilterItem, FilterTitle));
                        FilterTitle = SelectedFilterItem.Label;
                        FilterItems = children;
                        SelectedFilterItem = children.FirstOrDefault();
                    }

                    return true;
                case ControllerInput.B when filterStack.Count > 0:
                    var (parent, selected, title) = filterStack.Pop();
                    // Rebuild the root so "n selected" hints are current.
                    FilterItems = filterStack.Count == 0 ? BuildFilterMenu() : parent;
                    FilterTitle = title;
                    SelectedFilterItem = FilterItems.FirstOrDefault(a => a.Label == selected.Label) ?? FilterItems[0];
                    return true;
                case ControllerInput.B:
                case ControllerInput.RightStick:
                case ControllerInput.Start:
                case ControllerInput.Guide:
                    CloseFilters();
                    return true;
            }

            return true;
        }

        public void OpenMainMenu()
        {
            // With notifications waiting, the menu starts with them (the bell in the header shows how many).
            var count = Notifications.Count;
            ListMenuItems = count == 0
                ? MenuItems
                : new[] { new FullscreenMenuItem($"Notifications ({count})", new RelayCommand(OpenNotifications)) }.Concat(MenuItems).ToList();
            SelectedMenuItem = ListMenuItems[0];
            IsMenuPopup = false;
            Overlay = FullscreenOverlay.MainMenu;
        }

        public void OpenNotifications()
        {
            SelectedNotification = Notifications.Messages.FirstOrDefault();
            Overlay = FullscreenOverlay.Notifications;
        }

        private bool HandleNotifications(ControllerInput input)
        {
            var messages = Notifications.Messages;
            var index = SelectedNotification == null ? -1 : messages.IndexOf(SelectedNotification);
            void SelectNear(int at)
            {
                SelectedNotification = messages.Count == 0 ? null : messages[Math.Clamp(at, 0, messages.Count - 1)];
            }

            switch (input)
            {
                case ControllerInput.DPadUp:
                    SelectNear(index - 1);
                    return true;
                case ControllerInput.DPadDown:
                    SelectNear(index < 0 ? 0 : index + 1);
                    return true;
                case ControllerInput.A:
                    if (SelectedNotification is Playnite.SDK.NotificationMessage open)
                    {
                        // Its action (e.g. showing the game) happens on the grid; the message is dismissed, as upstream.
                        CloseOverlay();
                        open.ActivateCommand.Execute(null);
                    }

                    return true;
                case ControllerInput.X:
                    if (SelectedNotification is Playnite.SDK.NotificationMessage dismiss)
                    {
                        dismiss.CloseCommand.Execute(null);
                        SelectNear(index);
                    }

                    return true;
                case ControllerInput.Y:
                    Notifications.RemoveAll();
                    SelectedNotification = null;
                    return true;
                case ControllerInput.B:
                case ControllerInput.Back:
                case ControllerInput.Guide:
                    CloseOverlay();
                    return true;
            }

            return true;
        }

        /// <summary>Where B goes back to from the game menu (the grid or the details screen).</summary>
        private FullscreenOverlay menuReturn;

        /// <summary>The game menu is a popup by the game (upstream), the main menu a side panel.</summary>
        [ObservableProperty]
        private bool isMenuPopup;

        // Icons for menu rows (geometry, 24×24).
        private const string IconPlay = "M7,4 L20,12 L7,20 Z";
        private const string IconStop = "M6,6 H18 V18 H6 Z";
        private const string IconStar = "M12,2 L15,9 L22,9.5 L16.5,14 L18.5,21 L12,17 L5.5,21 L7.5,14 L2,9.5 L9,9 Z";
        private const string IconEye = "M12,5 C6,5 2,12 2,12 C2,12 6,19 12,19 C18,19 22,12 22,12 C22,12 18,5 12,5 Z M12,9 A3,3 0 1 0 12,15 A3,3 0 1 0 12,9 Z";
        private const string IconInfo = "M11,10 H13 V18 H11 Z M11,6 H13 V8 H11 Z";
        private const string IconDownload = "M11,3 H13 V13 L16.5,9.5 L18,11 L12,17 L6,11 L7.5,9.5 L11,13 Z M5,19 H19 V21 H5 Z";
        private const string IconRemove = "M6,4.5 L12,10.5 L18,4.5 L19.5,6 L13.5,12 L19.5,18 L18,19.5 L12,13.5 L6,19.5 L4.5,18 L10.5,12 L4.5,6 Z";
        private const string IconTrash = "M9,3 H15 V5 H20 V7 H4 V5 H9 Z M6,8 H18 L17,21 H7 Z";

        public void OpenGameMenu()
        {
            var game = Library.SelectedGame;
            if (game == null)
            {
                return;
            }

            // Upstream's game menu: play/install, favorite, hide, ..., remove, uninstall.
            var items = new List<FullscreenMenuItem>();
            if (Library.CanPlaySelected)
            {
                items.Add(new(game.PrimaryActionText, new RelayCommand(() => Library.PlayCommand.Execute(null)), game.IsInstalled ? IconPlay : IconDownload));
            }

            if (game.CanStopTracking)
            {
                items.Add(new(game.StopText, new RelayCommand(() => Library.CancelLaunchCommand.Execute(null)), IconStop));
            }

            if (Overlay != FullscreenOverlay.Details)
            {
                items.Add(new("Game details", new RelayCommand(OpenDetails), IconInfo));
            }

            items.Add(new(game.IsFavorite ? "Remove from Favorites" : "Add to Favorites", new RelayCommand(() => Library.SetFavorite(game, !game.IsFavorite)), IconStar));
            items.Add(new(game.IsHidden ? "Unhide this game" : "Hide this game", new RelayCommand(() => Library.SetHidden(game, !game.IsHidden)), IconEye));
            if (Library.Metadata != null && !Library.IsDownloadingMetadata)
            {
                items.Add(new("Download metadata", new RelayCommand(() => _ = Library.DownloadMetadataForGame(game)), IconDownload));
            }

            items.Add(new("Remove", new RelayCommand(() => ConfirmRemove(game)), IconRemove));
            if (Library.CanUninstallSelected)
            {
                items.Add(new("Uninstall", new RelayCommand(() => Library.UninstallCommand.Execute(null)), IconTrash));
            }

            menuReturn = Overlay == FullscreenOverlay.Details ? FullscreenOverlay.Details : FullscreenOverlay.None;
            ListMenuItems = items;
            SelectedMenuItem = items[0];
            IsMenuPopup = true;
            ListMenuHeader = game.Name;
            Overlay = FullscreenOverlay.GameMenu;
        }

        /// <summary>Upstream asks before removing; library games can also be kept out of later imports.</summary>
        private void ConfirmRemove(GameViewModel game)
        {
            var items = new List<FullscreenMenuItem>();
            if (game.IsLibraryGame)
            {
                items.Add(new("Remove and keep out of imports", new RelayCommand(() => RemoveGame(game, true)), IconRemove));
            }

            items.Add(new("Remove", new RelayCommand(() => RemoveGame(game, false)), IconRemove));
            items.Add(new("Cancel", new RelayCommand(() => { })));
            ListMenuItems = items;
            SelectedMenuItem = items.Last(); // the safe choice
            IsMenuPopup = true;
            ListMenuHeader = game.IsLibraryGame
                ? $"Remove {game.Name}? It stays installed in {game.Source}."
                : $"Remove {game.Name}? Its files on disk are not touched.";
            Overlay = FullscreenOverlay.GameMenu;
        }

        private void RemoveGame(GameViewModel game, bool excludeFromImport)
        {
            var index = Library.Games.IndexOf(game);
            Library.RemoveGame(game, excludeFromImport);
            menuReturn = FullscreenOverlay.None;
            if (Library.Games.Count > 0)
            {
                Library.SelectedGame = Library.Games[Math.Clamp(index, 0, Library.Games.Count - 1)];
            }
        }

        /// <summary>Title of the game menu popup (the game, or a question).</summary>
        [ObservableProperty]
        private string listMenuHeader;

        public void OpenDetails()
        {
            if (Library.SelectedGame != null)
            {
                Library.SelectedGame.EnsureBackground();
                DetailsButton = 0;
                Overlay = FullscreenOverlay.Details;
            }
        }

        /// <summary>Focused details button: 0 Play, 1 Game Options (left/right moves, as upstream).</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsPlayFocused), nameof(IsOptionsFocused))]
        private int detailsButton;

        public bool IsPlayFocused => DetailsButton == 0;
        public bool IsOptionsFocused => DetailsButton == 1;

        public void OpenSearch()
        {
            Keyboard.Text = Library.SearchText ?? string.Empty;
            Overlay = FullscreenOverlay.Search;
        }

        public void CloseOverlay()
        {
            Overlay = FullscreenOverlay.None;
            OnPropertyChanged(nameof(IsChoiceListOpen));
        }

        private void PickRandomGame()
        {
            if (Library.Games.Count > 0)
            {
                Library.SelectedGame = Library.Games[Random.Shared.Next(Library.Games.Count)];
                OpenDetails();
            }
        }

        /// <summary>The main action on a game: play it, or install it.</summary>
        private void Activate()
        {
            if (Library.PlayCommand.CanExecute(null))
            {
                Library.PlayCommand.Execute(null);
            }
        }

        /// <summary>Handles a navigation input from controller or keyboard. Returns true if used.</summary>
        /// <summary>F11: back to desktop mode, as the desktop's F11 opens this one.</summary>
        public void BackToDesktop() => shell.SwitchToDesktop();

        public bool HandleInput(ControllerInput input)
        {
            if (SwapConfirmCancel)
            {
                input = input switch
                {
                    ControllerInput.A => ControllerInput.B,
                    ControllerInput.B => ControllerInput.A,
                    _ => input
                };
            }

            switch (Overlay)
            {
                case FullscreenOverlay.MainMenu:
                case FullscreenOverlay.GameMenu:
                    return HandleListMenu(input);
                case FullscreenOverlay.Settings:
                    return HandleChoices(input);
                case FullscreenOverlay.Filters:
                    return HandleFilterMenu(input);
                case FullscreenOverlay.Search:
                    return HandleSearch(input);
                case FullscreenOverlay.Details:
                    return HandleDetails(input);
                case FullscreenOverlay.Notifications:
                    return HandleNotifications(input);
            }

            if (IsFilterPanelOpen)
            {
                switch (input)
                {
                    case ControllerInput.DPadLeft when Library.Games.IndexOf(Library.SelectedGame) % Math.Max(1, Columns) == 0:
                    case ControllerInput.DPadLeft when Library.SelectedGame == null:
                        FocusFilters();
                        return true;
                    case ControllerInput.RightStick:
                    case ControllerInput.B:
                        CloseFilters();
                        return true;
                    case ControllerInput.LeftStick:
                        FocusFilters();
                        SelectedFilterItem = FilterItems.LastOrDefault();
                        return true;
                }
            }

            var page = Columns * Rows;
            switch (input)
            {
                case ControllerInput.DPadLeft:
                    Library.MoveSelection(-1);
                    return true;
                case ControllerInput.DPadRight:
                    Library.MoveSelection(1);
                    return true;
                case ControllerInput.DPadUp:
                    Library.MoveSelection(-Columns);
                    return true;
                case ControllerInput.DPadDown:
                    Library.MoveSelection(Columns);
                    return true;
                case ControllerInput.TriggerLeft:
                    Library.MoveSelection(-page);
                    return true;
                case ControllerInput.TriggerRight:
                    Library.MoveSelection(page);
                    return true;
                case ControllerInput.LeftShoulder:
                    StepPreset(-1);
                    return true;
                case ControllerInput.RightShoulder:
                    StepPreset(1);
                    return true;
                case ControllerInput.A:
                    OpenDetails();
                    return true;
                case ControllerInput.X:
                    if (Library.SelectedGame?.CanStopTracking == true)
                    {
                        Library.CancelLaunchCommand.Execute(null);
                    }
                    else
                    {
                        Activate();
                    }

                    return true;
                case ControllerInput.Start:
                    OpenGameMenu();
                    return true;
                case ControllerInput.Back:
                    OpenMainMenu();
                    return true;
                case ControllerInput.RightStick:
                    OpenFilters();
                    return true;
                case ControllerInput.LeftStick:
                    OpenFilters(focusPresets: true);
                    return true;
                case ControllerInput.Y:
                    OpenSearch();
                    return true;
                case ControllerInput.B:
                    if (!Library.SearchText.IsNullOrEmpty())
                    {
                        Keyboard.Text = string.Empty; // B clears an active search
                    }

                    return true;
                case ControllerInput.Guide:
                    OpenMainMenu();
                    return true;
            }

            return false;
        }

        private void CloseListMenu()
        {
            var back = IsGameMenuOpen ? menuReturn : FullscreenOverlay.None;
            menuReturn = FullscreenOverlay.None;
            CloseOverlay();
            if (back == FullscreenOverlay.Details && Library.SelectedGame != null)
            {
                Overlay = FullscreenOverlay.Details;
            }
        }

        private bool HandleListMenu(ControllerInput input)
        {
            var items = ListMenuItems;
            var index = SelectedMenuItem == null ? 0 : items.ToList().IndexOf(SelectedMenuItem);
            switch (input)
            {
                case ControllerInput.DPadUp:
                    SelectedMenuItem = items[Math.Max(0, index - 1)];
                    return true;
                case ControllerInput.DPadDown:
                    SelectedMenuItem = items[Math.Min(items.Count - 1, index + 1)];
                    return true;
                case ControllerInput.A:
                    var item = SelectedMenuItem;
                    CloseListMenu();
                    if (item?.Command.CanExecute(null) == true)
                    {
                        item.Command.Execute(null);
                    }

                    return true;
                case ControllerInput.B:
                case ControllerInput.Start:
                case ControllerInput.Back:
                case ControllerInput.Guide:
                    CloseListMenu();
                    return true;
            }

            return true;
        }

        private bool HandleChoices(ControllerInput input)
        {
            var items = ChoiceItems;
            if (items.Count == 0)
            {
                CloseOverlay();
                return true;
            }

            var index = SelectedSetting == null ? 0 : items.ToList().IndexOf(SelectedSetting);
            switch (input)
            {
                case ControllerInput.DPadUp:
                    SelectedSetting = items[Math.Max(0, index - 1)];
                    return true;
                case ControllerInput.DPadDown:
                    SelectedSetting = items[Math.Min(items.Count - 1, index + 1)];
                    return true;
                case ControllerInput.DPadLeft:
                    SelectedSetting?.Step(-1);
                    return true;
                case ControllerInput.DPadRight:
                case ControllerInput.A:
                    SelectedSetting?.Step(1);
                    return true;
                case ControllerInput.B:
                case ControllerInput.Start:
                case ControllerInput.Back:
                case ControllerInput.Guide:
                    CloseSettings();
                    return true;
            }

            return true;
        }

        private bool HandleSearch(ControllerInput input)
        {
            switch (input)
            {
                case ControllerInput.DPadLeft:
                    Keyboard.Move(0, -1);
                    return true;
                case ControllerInput.DPadRight:
                    Keyboard.Move(0, 1);
                    return true;
                case ControllerInput.DPadUp:
                    Keyboard.Move(-1, 0);
                    return true;
                case ControllerInput.DPadDown:
                    Keyboard.Move(1, 0);
                    return true;
                case ControllerInput.A:
                    if (Keyboard.Press())
                    {
                        CloseOverlay(); // "Done"
                    }

                    return true;
                case ControllerInput.X:
                    Keyboard.Backspace();
                    return true;
                case ControllerInput.Y:
                    Keyboard.Type(" ");
                    return true;
                case ControllerInput.B:
                case ControllerInput.Start:
                    CloseOverlay();
                    return true;
            }

            return true;
        }

        private bool HandleDetails(ControllerInput input)
        {
            switch (input)
            {
                case ControllerInput.A when IsOptionsFocused:
                    OpenGameMenu();
                    return true;
                case ControllerInput.X:
                case ControllerInput.A:
                    if (Library.SelectedGame?.CanStopTracking == true)
                    {
                        Library.CancelLaunchCommand.Execute(null);
                    }
                    else
                    {
                        Activate();
                    }

                    return true;
                case ControllerInput.Start:
                    OpenGameMenu();
                    return true;
                case ControllerInput.DPadUp:
                    ScrollDetailsRequested?.Invoke(-1);
                    return true;
                case ControllerInput.DPadDown:
                    ScrollDetailsRequested?.Invoke(1);
                    return true;
                case ControllerInput.DPadLeft:
                    DetailsButton = 0;
                    return true;
                case ControllerInput.DPadRight:
                    DetailsButton = 1;
                    return true;
                case ControllerInput.LeftShoulder:
                    Library.MoveSelection(-1);
                    Library.SelectedGame?.EnsureBackground();
                    DetailsButton = 0;
                    return true;
                case ControllerInput.RightShoulder:
                    Library.MoveSelection(1);
                    Library.SelectedGame?.EnsureBackground();
                    DetailsButton = 0;
                    return true;
                case ControllerInput.B:
                case ControllerInput.Guide:
                    CloseOverlay();
                    return true;
            }

            return true;
        }

        public void Dispose()
        {
            // Presets are fullscreen-only; desktop mode starts unfiltered.
            Reset(Library, LibrarySort.Name);
            Clock.Dispose();
            Power.Dispose();
        }
    }

    public partial class KeyboardKey : ObservableObject
    {
        public string Label { get; }
        public string Value { get; }
        public double Width { get; }

        [ObservableProperty]
        private bool isSelected;

        public KeyboardKey(string label, string value, double width = 64)
        {
            Label = label;
            Value = value;
            Width = width;
        }
    }

    /// <summary>A controller-driven keyboard for search: d-pad moves, A types.</summary>
    public partial class OnScreenKeyboard : ObservableObject
    {
        public const string BackspaceKey = "\b";
        public const string ClearKey = "\u0018";
        public const string DoneKey = "\n";

        public IReadOnlyList<IReadOnlyList<KeyboardKey>> Rows { get; }
        private int row;
        private int column;

        [ObservableProperty]
        private string text = string.Empty;

        public event Action<string> TextChanged;

        public OnScreenKeyboard()
        {
            static List<KeyboardKey> Line(string chars) => chars.Select(c => new KeyboardKey(c.ToString(), c.ToString().ToLowerInvariant())).ToList();
            Rows = new List<IReadOnlyList<KeyboardKey>>
            {
                Line("1234567890"),
                Line("QWERTYUIOP"),
                Line("ASDFGHJKL'"),
                Line("ZXCVBNM-:."),
                new List<KeyboardKey>
                {
                    new("Space", " ", 200), new("⌫", BackspaceKey, 120), new("Clear", ClearKey, 120), new("Done", DoneKey, 160)
                }
            };

            Select(1, 0);
        }

        partial void OnTextChanged(string value) => TextChanged?.Invoke(value ?? string.Empty);

        public KeyboardKey Current => Rows[row][column];

        private void Select(int newRow, int newColumn)
        {
            Current.IsSelected = false;
            row = newRow;
            column = Math.Clamp(newColumn, 0, Rows[row].Count - 1);
            Current.IsSelected = true;
        }

        public void Move(int rowDelta, int columnDelta)
        {
            var newRow = (row + rowDelta + Rows.Count) % Rows.Count;
            // Keep roughly the same horizontal position between rows of different lengths.
            var newColumn = rowDelta == 0
                ? (column + columnDelta + Rows[row].Count) % Rows[row].Count
                : (int)Math.Round((double)column * (Rows[newRow].Count - 1) / Math.Max(1, Rows[row].Count - 1));
            Select(newRow, newColumn);
        }

        /// <summary>Types the selected key. Returns true for "Done".</summary>
        public bool Press()
        {
            switch (Current.Value)
            {
                case DoneKey:
                    return true;
                case BackspaceKey:
                    Backspace();
                    break;
                case ClearKey:
                    Text = string.Empty;
                    break;
                default:
                    Type(Current.Value);
                    break;
            }

            return false;
        }

        public void Type(string value) => Text = (Text ?? string.Empty) + value;

        public void Backspace()
        {
            if (!Text.IsNullOrEmpty())
            {
                Text = Text[..^1];
            }
        }
    }
}
