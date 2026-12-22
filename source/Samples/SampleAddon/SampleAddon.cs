using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace SampleAddon
{
    /// <summary>The generic plugin's settings: kept in the add-on's data folder by Playnite's SDK.</summary>
    public class SampleSettings : ObservableObject, ISettings
    {
        private readonly SamplePlugin plugin;
        private SampleSettings editingCopy;

        private string tagName = "Tested";
        public string TagName { get => tagName; set => SetValue(ref tagName, value); }

        public SampleSettings()
        {
        }

        public SampleSettings(SamplePlugin plugin)
        {
            this.plugin = plugin;
            if (plugin.LoadPluginSettings<SampleSettings>() is SampleSettings saved)
            {
                TagName = saved.TagName;
            }
        }

        public void BeginEdit() => editingCopy = new SampleSettings { TagName = TagName };

        public void CancelEdit() => TagName = editingCopy?.TagName ?? TagName;

        public void EndEdit() => plugin?.SavePluginSettings(this);

        public bool VerifySettings(out List<string> errors)
        {
            errors = new List<string>();
            if (string.IsNullOrWhiteSpace(TagName))
            {
                errors.Add("The tag name can't be empty.");
            }

            return errors.Count == 0;
        }
    }

    /// <summary>Menus, events and settings.</summary>
    public class SamplePlugin : GenericPlugin
    {
        public static readonly Guid PluginId = Guid.Parse("5a3d1c33-7e0b-4f4e-9d1e-2b7a8c0f5a01");

        public override Guid Id => PluginId;

        public SampleSettings Settings { get; }

        /// <summary>What happened, in order (the tests read it).</summary>
        public List<string> Events { get; } = new();

        public SamplePlugin(IPlayniteAPI api) : base(api)
        {
            Settings = new SampleSettings(this);
            Properties = new GenericPluginProperties { HasSettings = true };
            // "sample <text>" in the search window searches the library's game names here.
            Searches = new List<SearchSupport> { new SearchSupport("sample", "Sample search", new SampleSearch(api)) };
        }

        public override IEnumerable<SidebarItem> GetSidebarItems()
        {
            yield return new SidebarItem
            {
                Title = "Sample action",
                Type = SiderbarItemType.Button,
                Icon = "S",
                Activated = () => Events.Add("sidebar button")
            };
            yield return new SidebarItem
            {
                Title = "Sample view",
                Type = SiderbarItemType.View,
                Opened = () =>
                {
                    Events.Add("view opened");
                    return new TextBlock { Name = "SampleView", Text = $"Sample view: {PlayniteApi.Database.Games.Count} games", Margin = new Avalonia.Thickness(20) };
                },
                Closed = () => Events.Add("view closed")
            };
        }

        public override IEnumerable<TopPanelItem> GetTopPanelItems()
        {
            yield return new TopPanelItem { Title = "Sample top panel", Icon = "T", Activated = () => Events.Add("top panel") };
        }

        public override IEnumerable<SearchItem> GetSearchGlobalCommands()
        {
            yield return new SearchItem("Sample command", "Run", () => Events.Add("search command")) { Description = "Sample" };
        }

        public override void OnDesktopControllerButtonStateChanged(OnControllerButtonStateChangedArgs args) => Events.Add($"button {args.Button} {args.State}");

        public override ISettings GetSettings(bool firstRunSettings) => Settings;

        public override UserControl GetSettingsView(bool firstRunView)
        {
            var box = new TextBox { Name = "SampleTagName", Width = 240, HorizontalAlignment = HorizontalAlignment.Left };
            box.Bind(TextBox.TextProperty, new Binding(nameof(SampleSettings.TagName)) { Mode = BindingMode.TwoWay });
            return new UserControl
            {
                Content = new StackPanel
                {
                    Spacing = 8,
                    Children =
                    {
                        new TextBlock { Text = "Tag added by Sample › Tag Games" },
                        box
                    }
                }
            };
        }

        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            Events.Add("started");
            PlayniteApi.Notifications.Add("sample-started", "Sample add-on loaded.", NotificationType.Info);
        }

        public override void OnGameStarting(OnGameStartingEventArgs args)
        {
            Events.Add($"starting {args.Game.Name}");
            if (args.Game.Name.Contains("Blocked"))
            {
                args.CancelStartup = true;
            }
        }

        public override void OnGameStarted(OnGameStartedEventArgs args) => Events.Add($"started {args.Game.Name}");

        public override void OnGameStopped(OnGameStoppedEventArgs args) => Events.Add($"stopped {args.Game.Name}");

        public override void OnGameSelected(OnGameSelectedEventArgs args) => Events.Add($"selected {string.Join(",", args.NewValue.Select(a => a.Name))}");

        public override void OnLibraryUpdated(OnLibraryUpdatedEventArgs args) => Events.Add("library updated");

        public override void OnGameInstalled(OnGameInstalledEventArgs args) => Events.Add($"installed {args.Game.Name}");

        public override IEnumerable<GameMenuItem> GetGameMenuItems(GetGameMenuItemsArgs args)
        {
            yield return new GameMenuItem
            {
                MenuSection = "Sample",
                Description = "Tag Games",
                Action = a =>
                {
                    var tag = PlayniteApi.Database.Tags.Add(Settings.TagName);
                    foreach (var game in a.Games)
                    {
                        var current = PlayniteApi.Database.Games.Get(game.Id);
                        current.TagIds = (current.TagIds ?? new List<Guid>()).Union(new[] { tag.Id }).ToList();
                        PlayniteApi.Database.Games.Update(current);
                    }
                }
            };
        }

        public override IEnumerable<MainMenuItem> GetMainMenuItems(GetMainMenuItemsArgs args)
        {
            yield return new MainMenuItem
            {
                MenuSection = "@Sample",
                Description = "Count Games",
                Action = _ => PlayniteApi.Notifications.Add("sample-count", $"{PlayniteApi.Database.Games.Count} games in the library.", NotificationType.Info)
            };
        }
    }

    /// <summary>The sample's keyword search: games whose name contains the text.</summary>
    public class SampleSearch : SearchContext
    {
        private readonly IPlayniteAPI api;

        public SampleSearch(IPlayniteAPI api)
        {
            this.api = api;
            Label = "Sample";
        }

        public override IEnumerable<SearchItem> GetSearchResults(GetSearchResultsArgs args) =>
            api.Database.Games.Where(a => a.Name.Contains(args.SearchTerm ?? string.Empty, StringComparison.OrdinalIgnoreCase))
                .Select(a => new SearchItem(a.Name, "Select", () => api.MainView.SelectGame(a.Id)) { Description = "From the sample search" });
    }

    /// <summary>A library of two games: one installed (plays for a moment), one to install.</summary>
    public class SampleLibrary : LibraryPlugin
    {
        public static readonly Guid PluginId = Guid.Parse("5a3d1c33-7e0b-4f4e-9d1e-2b7a8c0f5a02");

        public override Guid Id => PluginId;
        public override string Name => "Sample Library";

        public SampleLibrary(IPlayniteAPI api) : base(api)
        {
        }

        public override IEnumerable<GameMetadata> GetGames(LibraryGetGamesArgs args)
        {
            yield return new GameMetadata { GameId = "sample-1", Name = "Sample Quest", IsInstalled = true, Source = new MetadataNameProperty("Sample Library") };
            yield return new GameMetadata { GameId = "sample-2", Name = "Sample Racer", IsInstalled = false, Source = new MetadataNameProperty("Sample Library") };
        }

        public override IEnumerable<PlayController> GetPlayActions(GetPlayActionsArgs args)
        {
            if (args.Game.PluginId == Id)
            {
                yield return new SamplePlayController(args.Game);
            }
        }

        public override IEnumerable<InstallController> GetInstallActions(GetInstallActionsArgs args)
        {
            if (args.Game.PluginId == Id)
            {
                yield return new SampleInstallController(args.Game);
            }
        }
    }

    /// <summary>"Plays" for half a second.</summary>
    public class SamplePlayController : PlayController
    {
        public SamplePlayController(Game game) : base(game)
        {
            Name = "Sample play";
        }

        public override void Play(PlayActionArgs args)
        {
            InvokeOnStarted(new GameStartedEventArgs());
            Task.Delay(500).ContinueWith(_ => InvokeOnStopped(new GameStoppedEventArgs(1)));
        }
    }

    /// <summary>"Installs" at once, into /tmp.</summary>
    public class SampleInstallController : InstallController
    {
        public SampleInstallController(Game game) : base(game)
        {
            Name = "Sample install";
        }

        public override void Install(InstallActionArgs args) =>
            Task.Delay(100).ContinueWith(_ => InvokeOnInstalled(new GameInstalledEventArgs(new GameInstallationData { InstallDirectory = "/tmp/sample-install" })));
    }

    /// <summary>A description and a genre for any game.</summary>
    public class SampleMetadata : MetadataPlugin
    {
        public static readonly Guid PluginId = Guid.Parse("5a3d1c33-7e0b-4f4e-9d1e-2b7a8c0f5a03");

        public override Guid Id => PluginId;
        public override string Name => "Sample Metadata";
        public override List<MetadataField> SupportedFields { get; } = new() { MetadataField.Description, MetadataField.Genres };

        public SampleMetadata(IPlayniteAPI api) : base(api)
        {
        }

        public override OnDemandMetadataProvider GetMetadataProvider(MetadataRequestOptions options) => new Provider(options.GameData);

        private sealed class Provider : OnDemandMetadataProvider
        {
            private readonly Game game;

            public Provider(Game game)
            {
                this.game = game;
            }

            public override List<MetadataField> AvailableFields { get; } = new() { MetadataField.Description, MetadataField.Genres };

            public override string GetDescription(GetMetadataFieldArgs args) => $"Sample description of {game.Name}.";

            public override IEnumerable<MetadataProperty> GetGenres(GetMetadataFieldArgs args) => new[] { new MetadataNameProperty("Sample Genre") };
        }
    }
}
