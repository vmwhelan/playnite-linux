using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Playnite.Linux;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace Playnite.UI.ViewModels
{
    /// <summary>One result: its thumbnail (loaded in the background) and size.</summary>
    public partial class WebImageRow : ObservableObject
    {
        public WebImage Image { get; }
        public string SizeText => Image.SizeText;
        public string Tip => string.IsNullOrWhiteSpace(Image.Title) ? Image.ImageUrl : $"{Image.Title}\n{Image.ImageUrl}";

        [ObservableProperty] private Bitmap thumbnail;

        public WebImageRow(WebImage image) => Image = image;
    }

    /// <summary>
    /// Upstream's "Select from web" for Edit Game's icon, cover and background: a Bing image search (the term
    /// from Settings › Metadata, with {Name} and the other variables filled in) shown as a grid of thumbnails.
    /// </summary>
    public partial class ImageSearchViewModel : ObservableObject
    {
        private static readonly HttpClient thumbnails = CreateThumbnailClient();
        private CancellationTokenSource cancel;

        public string Title { get; }
        public bool Transparent { get; }
        public bool? SafeSearch { get; }

        public ObservableCollection<WebImageRow> Results { get; } = new();

        [ObservableProperty] private string searchTerm;
        [ObservableProperty] private string statusText;
        [ObservableProperty] private bool isBusy;
        [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasSelection))] private WebImageRow selectedResult;

        public bool HasSelection => SelectedResult != null;

        /// <summary>Runs the search; tests replace it.</summary>
        public Func<string, bool?, bool, CancellationToken, Task<List<WebImage>>> SearchFunc { get; set; } =
            (term, safe, transparent, token) => new WebImageSearch().Search(term, safe, transparent, token);

        /// <summary>Gets thumbnail bytes; tests replace it.</summary>
        public Func<string, CancellationToken, Task<byte[]>> ThumbnailFunc { get; set; } = (url, token) => thumbnails.GetByteArrayAsync(url, token);

        public ImageSearchViewModel(string title, string term, bool? safeSearch, bool transparent)
        {
            Title = title;
            searchTerm = term;
            SafeSearch = safeSearch;
            Transparent = transparent;
        }

        private static HttpClient CreateThumbnailClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", WebImageSearch.UserAgent);
            return client;
        }

        public async Task Search()
        {
            cancel?.Cancel();
            cancel = new CancellationTokenSource();
            var token = cancel.Token;
            Results.Clear();
            SelectedResult = null;
            if (string.IsNullOrWhiteSpace(SearchTerm))
            {
                StatusText = "Type what to search for.";
                return;
            }

            IsBusy = true;
            StatusText = $"Searching Bing Images for “{SearchTerm.Trim()}”…";
            try
            {
                var images = await SearchFunc(SearchTerm.Trim(), SafeSearch, Transparent, token);
                if (token.IsCancellationRequested)
                {
                    return;
                }

                foreach (var image in images)
                {
                    Results.Add(new WebImageRow(image));
                }

                StatusText = images.Count == 0 ? "No images found. Try other words." : $"{images.Count} images. Double-click one to use it.";
                _ = LoadThumbnails(Results.ToList(), token);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                Playnite.SDK.LogManager.GetLogger().Warn($"Web image search failed: {e.Message}");
                StatusText = $"The search failed: {e.Message}";
            }
            finally
            {
                if (!token.IsCancellationRequested)
                {
                    IsBusy = false;
                }
            }
        }

        private async Task LoadThumbnails(List<WebImageRow> rows, CancellationToken token)
        {
            using var gate = new SemaphoreSlim(6);
            await Task.WhenAll(rows.Select(async row =>
            {
                await gate.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    var bytes = await ThumbnailFunc(row.Image.ThumbnailUrl, token).ConfigureAwait(false);
                    if (bytes?.Length > 0 && !token.IsCancellationRequested)
                    {
                        var bitmap = Bitmap.DecodeToWidth(new MemoryStream(bytes), 220);
                        Avalonia.Threading.Dispatcher.UIThread.Post(() => row.Thumbnail = bitmap);
                    }
                }
                catch (Exception)
                {
                    // A thumbnail that won't load just stays blank.
                }
                finally
                {
                    gate.Release();
                }
            }));
        }

        public void Cancel() => cancel?.Cancel();
    }
}
