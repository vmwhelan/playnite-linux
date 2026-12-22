using Playnite.Metadata;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Playnite.Common;
using Playnite.UI.ViewModels;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite.UI.Views
{
    public partial class EditGameWindow : Window
    {
        private readonly CancellationTokenSource cancel = new();

        public EditGameWindow()
        {
            InitializeComponent();
            Opened += (_, _) => NameBox.Focus();
            Closed += (_, _) => cancel.Cancel();
        }

        /// <summary>The metadata sources for "Download Metadata…"; null hides it.</summary>
        public Playnite.Metadata.MetadataUpdater Metadata { get; set; }

        /// <summary>For the web image search terms and safe search; null uses upstream's defaults.</summary>
        public PlayniteSettings AppSettings { get; set; }

        /// <summary>Shows the web image search; tests replace it.</summary>
        public System.Func<ImageSearchViewModel, Task<Playnite.Linux.WebImage>> ShowImageSearch { get; set; }

        /// <summary>The search term for an image slot: Settings › Metadata's term (or upstream's default) with the game's values.</summary>
        public string ImageSearchTerm(ImageSlot slot)
        {
            var kind = slot == Model.Icon ? "icon" : slot == Model.Background ? "background" : "cover";
            var custom = kind switch
            {
                "icon" => AppSettings?.WebImageSarchIconTerm,
                "background" => AppSettings?.WebImageSarchBackgroundTerm,
                _ => AppSettings?.WebImageSarchCoverTerm
            };
            int? year = Playnite.SDK.Models.ReleaseDate.TryDeserialize(Model.ReleaseDate?.Trim() ?? string.Empty, out var date) ? date.Year : null;
            return Playnite.Linux.WebImageSearch.ExpandTerm(string.IsNullOrWhiteSpace(custom) ? Playnite.Linux.WebImageSearch.DefaultTerm(kind) : custom,
                Model.Name, year, Model.Platforms.CheckedNames.FirstOrDefault(), Model.Developers.CheckedNames, Model.Publishers.CheckedNames);
        }

        private async void OnImageSearch(object sender, RoutedEventArgs e)
        {
            var slot = Item<ImageSlot>(sender);
            if (slot == null)
            {
                return;
            }

            bool? safe = AppSettings?.WebImageSafeSearch switch
            {
                SafeSearchSettings.On => true,
                SafeSearchSettings.Off => false,
                _ => null
            };
            var search = new ImageSearchViewModel($"{slot.Title}: search the web", ImageSearchTerm(slot), safe, transparent: slot == Model.Icon);
            var chosen = ShowImageSearch != null
                ? await ShowImageSearch(search)
                : await new ImageSearchWindow { DataContext = search }.ShowDialog<Playnite.Linux.WebImage>(this);
            if (chosen == null)
            {
                return;
            }

            Model.StatusText = "Downloading the image…";
            try
            {
                // The full image; if its site refuses, the search's thumbnail is better than nothing.
                var file = await Task.Run(() => EditGameViewModel.DownloadToTemp(Metadata, chosen.ImageUrl)
                    ?? EditGameViewModel.DownloadToTemp(Metadata, chosen.ThumbnailUrl));
                if (file == null)
                {
                    Model.StatusText = "The image couldn't be downloaded.";
                    return;
                }

                slot.SetFile(file);
                Model.StatusText = null;
            }
            catch (Exception ex)
            {
                Model.StatusText = $"The image couldn't be downloaded: {ex.Message}";
            }
        }

        private EditGameViewModel Model => (EditGameViewModel)DataContext;

        public static readonly FilePickerFileType ImageFiles = new("Images") { Patterns = new[] { "*.jpg", "*.jpeg", "*.png", "*.webp", "*.bmp", "*.ico" } };

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            MetadataButton.IsVisible = Metadata != null;
        }

        /// <summary>Asks for one local file; null if cancelled.</summary>
        public static async Task<string> PickFile(TopLevel owner, string title, IReadOnlyList<FilePickerFileType> types = null)
        {
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                FileTypeFilter = types
            });
            return files.FirstOrDefault()?.TryGetLocalPath();
        }

        private Task<string> PickFolder(string title) => PickFolder(this, title);

        /// <summary>Asks for one local folder; null if cancelled.</summary>
        public static async Task<string> PickFolder(TopLevel owner, string title)
        {
            var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
            return folders.FirstOrDefault()?.TryGetLocalPath();
        }

        private static T Item<T>(object sender) where T : class => (sender as Control)?.DataContext as T;

        // General: "+" adds a new value to a field.
        private void OnAddValue(object sender, RoutedEventArgs e)
        {
            var box = (sender as Control)?.GetVisualParent()?.GetVisualChildren().OfType<TextBox>().FirstOrDefault();
            AddValue(box);
        }

        private void OnNewValueKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                AddValue(sender as TextBox);
                e.Handled = true;
            }
        }

        private static void AddValue(TextBox box)
        {
            if (box?.DataContext is PickerField field && !string.IsNullOrWhiteSpace(box.Text))
            {
                field.Add(box.Text);
                box.Text = string.Empty;
            }
        }

        // Media
        private async void OnImageFile(object sender, RoutedEventArgs e)
        {
            var slot = Item<ImageSlot>(sender);
            slot?.SetFile(await PickFile(this, slot.Title, new[] { ImageFiles }));
        }

        private async void OnImageUrl(object sender, RoutedEventArgs e)
        {
            var slot = Item<ImageSlot>(sender);
            var url = await TextPrompt.Show(this, slot?.Title, "Image URL", "https://");
            if (slot == null || string.IsNullOrWhiteSpace(url))
            {
                return;
            }

            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
            {
                Model.StatusText = "That isn't an http(s) address.";
                return;
            }

            Model.StatusText = "Downloading the image…";
            try
            {
                var file = await Task.Run(() => EditGameViewModel.DownloadToTemp(Metadata, uri.ToString()));
                if (file == null)
                {
                    Model.StatusText = "The image couldn't be downloaded.";
                    return;
                }

                slot.SetFile(file);
                Model.StatusText = null;
            }
            catch (Exception ex)
            {
                Model.StatusText = $"The image couldn't be downloaded: {ex.Message}";
            }
        }

        private void OnImageRemove(object sender, RoutedEventArgs e) => Item<ImageSlot>(sender)?.Remove();

        private void OnOpenFilesFolder(object sender, RoutedEventArgs e)
        {
            System.IO.Directory.CreateDirectory(Model.FilesFolder);
            ProcessStarter.StartUrl(Model.FilesFolder);
        }

        // Links
        private void OnAddLink(object sender, RoutedEventArgs e) => Model.AddLink();
        private void OnLinkUp(object sender, RoutedEventArgs e) => EditGameViewModel.Move(Model.Links, Item<LinkRow>(sender), -1);
        private void OnLinkDown(object sender, RoutedEventArgs e) => EditGameViewModel.Move(Model.Links, Item<LinkRow>(sender), 1);
        private void OnLinkRemove(object sender, RoutedEventArgs e) => Model.Links.Remove(Item<LinkRow>(sender));

        // Installation
        private async void OnBrowseInstallDir(object sender, RoutedEventArgs e)
        {
            Model.InstallDirectory = await PickFolder("Installation folder") ?? Model.InstallDirectory;
        }

        private async void OnCalculateSize(object sender, RoutedEventArgs e)
        {
            var folder = Model.InstallDirectory;
            Model.StatusText = "Calculating the install size…";
            var size = await Task.Run(() => Playnite.Linux.InstallSize.Calculate(folder));
            Model.InstallSize = size?.ToString() ?? Model.InstallSize;
            Model.StatusText = size == null ? "The installation folder doesn't exist." : null;
        }

        private void OnAddRom(object sender, RoutedEventArgs e) => Model.AddRom();
        private void OnRemoveRom(object sender, RoutedEventArgs e) => Model.Roms.Remove(Item<RomRow>(sender));

        private async void OnBrowseRom(object sender, RoutedEventArgs e)
        {
            var rom = Item<RomRow>(sender);
            var path = await PickFile(this, "Image, ROM or ISO file");
            if (rom != null && path != null)
            {
                rom.Path = path;
                if (string.IsNullOrWhiteSpace(rom.Name))
                {
                    rom.Name = System.IO.Path.GetFileNameWithoutExtension(path);
                }
            }
        }

        // Actions
        private void OnAddAction(object sender, RoutedEventArgs e) => Model.AddAction();
        private void OnActionUp(object sender, RoutedEventArgs e) => EditGameViewModel.Move(Model.Actions, Item<ActionRow>(sender), -1);
        private void OnActionDown(object sender, RoutedEventArgs e) => EditGameViewModel.Move(Model.Actions, Item<ActionRow>(sender), 1);
        private void OnActionRemove(object sender, RoutedEventArgs e) => Model.Actions.Remove(Item<ActionRow>(sender));

        private async void OnBrowseActionPath(object sender, RoutedEventArgs e)
        {
            var action = Item<ActionRow>(sender);
            var path = await PickFile(this, "Program to run");
            if (action != null && path != null)
            {
                action.Path = path;
            }
        }

        // Bottom bar
        /// <summary>Upstream's "Download Metadata…": a menu of sources, then "Select Item" for the one chosen.</summary>
        private void OnDownloadMetadata(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu();
            foreach (var source in Metadata?.AllSources ?? new List<IMetadataSource>())
            {
                var item = new MenuItem
                {
                    Header = source.Id == "steam" ? "Official Store (Steam)" : source.Name,
                    IsEnabled = source.IsReady
                };
                if (!source.IsReady)
                {
                    ToolTip.SetTip(item, "Not set up: see Settings › Metadata");
                }

                item.Click += async (_, _) => await DownloadFrom(source);
                menu.Items.Add(item);
            }

            if (menu.Items.Count == 0)
            {
                Model.StatusText = "No metadata source is set up. Choose them in Settings › Metadata.";
                return;
            }

            menu.Open(MetadataButton);
        }

        private async Task DownloadFrom(IMetadataSource source)
        {
            var probe = Model.ProbeGame();
            var chosen = await SelectItemDialog.Show(this, $"Select Item - {source.Name}", Model.Name,
                (query, token) => source.Search(query, token),
                token => source.FindMatchId(probe, token));
            if (chosen == null)
            {
                return;
            }

            Model.IsDownloading = true;
            Model.StatusText = $"Downloading {chosen.Title} from {source.Name}…";
            try
            {
                var data = await Task.Run(() => source.FetchResult(chosen, cancel.Token), cancel.Token);
                if (data == null)
                {
                    Model.StatusText = $"{source.Name} has no data for {chosen.Title}.";
                    return;
                }

                var changes = await Model.PrepareChanges(data, Metadata, cancel.Token);
                var conflicts = changes.Where(a => a.IsConflict).ToList();
                if (conflicts.Count > 0 && !await MetadataCompareDialog.Show(this, source.Name, conflicts))
                {
                    Model.StatusText = "Metadata not used.";
                    return;
                }

                Model.ApplyChanges(changes);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Model.StatusText = $"Download failed: {ex.Message}";
            }
            finally
            {
                Model.IsDownloading = false;
            }
        }

        private void OnSave(object sender, RoutedEventArgs e)
        {
            try
            {
                Model.Save();
                Close(true);
            }
            catch (Exception ex)
            {
                Model.StatusText = $"Couldn't save: {ex.Message}";
            }
        }

        private void OnCancel(object sender, RoutedEventArgs e) => Close(false);
    }
}
