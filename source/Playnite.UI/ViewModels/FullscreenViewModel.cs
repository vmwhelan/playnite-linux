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
    public record FullscreenMenuItem(string Title, IRelayCommand Command);

    public static class FullscreenConverters
    {
        /// <summary>"Darken not-installed games" on: the dark layer shows.</summary>
        public static readonly Avalonia.Data.Converters.FuncValueConverter<bool, double> DarkenOpacity = new(on => on ? 1 : 0);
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
        Settings
    }

    /// <summary>
    /// Fullscreen mode, modeled on upstream's default fullscreen theme: filter presets on top,
    /// a grid of large tiles, button prompts below, and overlays for game details, the game
    /// menu, the main menu, filters, search and settings. Controller mapping follows upstream:
    /// A details, X play/install, Start game menu, Back filters, Y search, Guide main menu,
    /// LB/RB presets, LT/RT page.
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

        public int Columns => Math.Clamp(appSettings?.Fullscreen.Columns ?? 4, 2, 10);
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
            nameof(IsSearchOpen), nameof(IsSettingsOpen), nameof(IsListMenuOpen), nameof(ListMenuTitle), nameof(IsGridActive))]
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

        public bool IsDetailsOpen => Overlay == FullscreenOverlay.Details;
        public bool IsGameMenuOpen => Overlay == FullscreenOverlay.GameMenu;
        public bool IsMenuOpen => Overlay == FullscreenOverlay.MainMenu;
        public bool IsFiltersOpen => Overlay == FullscreenOverlay.Filters;
        public bool IsSearchOpen => Overlay == FullscreenOverlay.Search;
        public bool IsSettingsOpen => Overlay == FullscreenOverlay.Settings;
        public bool IsListMenuOpen => IsGameMenuOpen || IsMenuOpen;
        public bool IsChoiceListOpen => IsFiltersOpen || IsSettingsOpen;
        public bool IsGridActive => Overlay == FullscreenOverlay.None;
        public string ListMenuTitle => IsGameMenuOpen ? Library.SelectedGame?.Name ?? "Game" : "Menu";
        public string ChoiceListTitle => IsFiltersOpen ? "Filters" : "Settings";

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
                new("All", l => Reset(l, LibrarySort.Name)),
                new("Installed", l => { Reset(l, LibrarySort.Name); l.Filters.Installed = true; }),
                new("Recently played", l => { Reset(l, LibrarySort.LastPlayed); l.Filters.Installed = true; }),
                new("Favorites", l => { Reset(l, LibrarySort.Name); l.Filters.Favorites = true; }),
                new("Most played", l => Reset(l, LibrarySort.Playtime)),
            };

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

        public void OpenFilters()
        {
            ChoiceItems = BuildFilterChoices();
            SelectedSetting = ChoiceItems.FirstOrDefault();
            Overlay = FullscreenOverlay.Filters;
            OnPropertyChanged(nameof(IsChoiceListOpen));
            OnPropertyChanged(nameof(ChoiceListTitle));
        }

        /// <summary>The filter panel as controller-friendly choices: one value per list.</summary>
        private IReadOnlyList<ChoiceSetting> BuildFilterChoices()
        {
            var filters = Library.Filters;
            var items = new List<ChoiceSetting>
            {
                new("Filters", "Show", null, new[]
                    {
                        new SettingOption("All games", 0), new SettingOption("Installed", 1), new SettingOption("Not installed", 2)
                    },
                    filters.Installed == filters.NotInstalled ? 0 : filters.Installed ? 1 : 2,
                    v => { filters.Installed = (int)v == 1; filters.NotInstalled = (int)v == 2; }),
                ChoiceSetting.Toggle("Filters", "Favorites only", null, filters.Favorites, v => filters.Favorites = v),
                new("Filters", "Sort by", null,
                    Library.SortOptions.Select(a => new SettingOption(LibrarySortNames.Converter.Convert(a, typeof(string), null, null) as string, a)).ToList(),
                    Library.Sort, v => Library.Sort = (LibrarySort)v),
            };

            foreach (var group in filters.Groups.Where(a => a.HasOptions && a.Title is "Library" or "Platform" or "Genre" or "Category" or "Completion"))
            {
                var options = new List<SettingOption> { new SettingOption("Any", Guid.Empty) };
                options.AddRange(group.Options.Select(a => new SettingOption($"{a.Name} ({a.Count})", a.Id)));
                var current = group.Options.FirstOrDefault(a => a.IsChecked)?.Id ?? Guid.Empty;
                var captured = group;
                items.Add(new ChoiceSetting("Filters", group.Title, null, options, current, v =>
                {
                    foreach (var option in captured.Options)
                    {
                        option.IsChecked = option.Id == (Guid)v;
                    }
                }));
            }

            return items;
        }

        public void OpenMainMenu()
        {
            ListMenuItems = MenuItems;
            SelectedMenuItem = MenuItems[0];
            Overlay = FullscreenOverlay.MainMenu;
        }

        public void OpenGameMenu()
        {
            var game = Library.SelectedGame;
            if (game == null)
            {
                return;
            }

            var items = new List<FullscreenMenuItem>();
            if (Library.CanPlaySelected)
            {
                items.Add(new(game.PrimaryActionText, new RelayCommand(() => Library.PlayCommand.Execute(null))));
            }

            if (game.CanStopTracking)
            {
                items.Add(new(game.StopText, new RelayCommand(() => Library.CancelLaunchCommand.Execute(null))));
            }

            items.Add(new("Game details", new RelayCommand(OpenDetails)));
            items.Add(new(game.FavoriteMenuText, new RelayCommand(() => Library.SetFavorite(game, !game.IsFavorite))));
            items.Add(new(game.HiddenMenuText, new RelayCommand(() => Library.SetHidden(game, !game.IsHidden))));
            if (Library.Metadata != null && !Library.IsDownloadingMetadata)
            {
                items.Add(new("Download metadata", new RelayCommand(() => _ = Library.DownloadMetadataForGame(game))));
            }

            if (Library.CanUninstallSelected)
            {
                items.Add(new("Uninstall", new RelayCommand(() => Library.UninstallCommand.Execute(null))));
            }

            ListMenuItems = items;
            SelectedMenuItem = items[0];
            Overlay = FullscreenOverlay.GameMenu;
        }

        public void OpenDetails()
        {
            if (Library.SelectedGame != null)
            {
                Library.SelectedGame.EnsureBackground();
                Overlay = FullscreenOverlay.Details;
            }
        }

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
                case FullscreenOverlay.Filters:
                    return HandleChoices(input);
                case FullscreenOverlay.Search:
                    return HandleSearch(input);
                case FullscreenOverlay.Details:
                    return HandleDetails(input);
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
                    OpenFilters();
                    return true;
                case ControllerInput.Y:
                    OpenSearch();
                    return true;
                case ControllerInput.B:
                    if (!Library.SearchText.IsNullOrEmpty())
                    {
                        Keyboard.Text = string.Empty; // B clears an active search first
                        return true;
                    }

                    OpenMainMenu();
                    return true;
                case ControllerInput.Guide:
                    OpenMainMenu();
                    return true;
            }

            return false;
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
                    CloseOverlay();
                    if (item?.Command.CanExecute(null) == true)
                    {
                        item.Command.Execute(null);
                    }

                    return true;
                case ControllerInput.B:
                case ControllerInput.Start:
                case ControllerInput.Guide:
                    CloseOverlay();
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
                case ControllerInput.Y when IsFiltersOpen:
                    if (SelectedPreset == Presets[0])
                    {
                        Presets[0].Apply(Library);
                    }
                    else
                    {
                        SelectedPreset = Presets[0];
                    }

                    OpenFilters();
                    return true;
                case ControllerInput.B:
                case ControllerInput.Start:
                case ControllerInput.Back:
                case ControllerInput.Guide:
                    if (IsSettingsOpen)
                    {
                        CloseSettings();
                    }
                    else
                    {
                        CloseOverlay();
                        Library.SelectedGame ??= Library.Games.FirstOrDefault();
                    }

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
                case ControllerInput.LeftShoulder:
                    Library.MoveSelection(-1);
                    Library.SelectedGame?.EnsureBackground();
                    return true;
                case ControllerInput.DPadRight:
                case ControllerInput.RightShoulder:
                    Library.MoveSelection(1);
                    Library.SelectedGame?.EnsureBackground();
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
