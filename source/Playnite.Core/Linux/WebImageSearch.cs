using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite.Linux
{
    /// <summary>One image found by a web search.</summary>
    public class WebImage
    {
        public string ImageUrl { get; init; }
        public string ThumbnailUrl { get; init; }
        public int Width { get; init; }
        public int Height { get; init; }
        public string Title { get; init; }
        /// <summary>The page the image is on.</summary>
        public string PageUrl { get; init; }

        public string SizeText => Width > 0 && Height > 0 ? $"{Width}×{Height}" : string.Empty;
    }

    /// <summary>
    /// Upstream's web image search for Edit Game's icon, cover and background. Upstream reads Google's or DuckDuckGo's
    /// results in a hidden browser; here Bing Images' results page is read directly (one request per search; DuckDuckGo
    /// challenges direct requests). Only the search term is sent, and only when the user searches.
    /// </summary>
    public class WebImageSearch
    {
        public const string UserAgent = "Mozilla/5.0 (X11; Linux x86_64; rv:140.0) Gecko/20100101 Firefox/140.0";
        private readonly HttpClient http;

        public WebImageSearch(HttpClient http = null)
        {
            this.http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        }

        /// <summary>Upstream's default search terms, the name quoted as a phrase (Settings › Metadata can change them).</summary>
        public static string DefaultTerm(string kind) => kind switch
        {
            "icon" => "\"{Name}\" icon",
            "background" => "\"{Name}\" wallpaper",
            _ => "\"{Name}\" cover"
        };

        /// <summary>Upstream's search term variables: {Name}, {ReleaseYear}, {Platform}, {Developers}, {Publishers}.</summary>
        public static string ExpandTerm(string term, string name, int? releaseYear, string platform, IEnumerable<string> developers, IEnumerable<string> publishers)
        {
            string Replace(string input, string variable, string value) =>
                Regex.Replace(input, Regex.Escape(variable), (value ?? string.Empty).Replace("$", "$$"), RegexOptions.IgnoreCase);
            var result = Replace(term ?? string.Empty, "{Name}", name);
            result = Replace(result, "{ReleaseYear}", releaseYear?.ToString());
            result = Replace(result, "{Platform}", platform);
            result = Replace(result, "{Developers}", string.Join(", ", developers ?? Enumerable.Empty<string>()));
            result = Replace(result, "{Publishers}", string.Join(", ", publishers ?? Enumerable.Empty<string>()));
            return Regex.Replace(result, @"\s+", " ").Trim();
        }

        /// <summary>The results page for a search. <paramref name="safeSearch"/>: true strict, false off, null moderate.</summary>
        public static string SearchUrl(string term, bool? safeSearch, bool transparent)
        {
            var adult = safeSearch switch { true => "strict", false => "off", _ => "moderate" };
            var url = $"https://www.bing.com/images/async?q={Uri.EscapeDataString(term.Trim())}&first=0&count=60&adlt={adult}";
            return transparent ? url + "&qft=" + Uri.EscapeDataString("+filterui:photo-transparent") : url;
        }

        /// <summary>Searches Bing Images. <paramref name="transparent"/> asks for transparent images (icons).</summary>
        public async Task<List<WebImage>> Search(string term, bool? safeSearch = null, bool transparent = false, CancellationToken token = default)
        {
            if (string.IsNullOrWhiteSpace(term))
            {
                return new List<WebImage>();
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, SearchUrl(term, safeSearch, transparent));
            request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            request.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml");
            request.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.5");
            using var response = await http.SendAsync(request, token);
            response.EnsureSuccessStatusCode();
            return Parse(await response.Content.ReadAsStringAsync(token));
        }

        private static readonly Regex resultLink = new Regex(@"<a\s[^>]*class=""iusc""[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex attribute = new Regex(@"\s(m|href)=""([^""]*)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Each result is a link whose m attribute holds its details (murl image, turl thumbnail, purl page, t title) and whose href has the size.</summary>
        public static List<WebImage> Parse(string html)
        {
            var result = new List<WebImage>();
            foreach (Match link in resultLink.Matches(html ?? string.Empty))
            {
                var attributes = attribute.Matches(link.Value).ToDictionary(a => a.Groups[1].Value.ToLowerInvariant(), a => System.Net.WebUtility.HtmlDecode(a.Groups[2].Value));
                if (!attributes.TryGetValue("m", out var json))
                {
                    continue;
                }

                try
                {
                    using var doc = JsonDocument.Parse(json);
                    var root = doc.RootElement;
                    string Text(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                    var image = Text("murl");
                    if (!Uri.TryCreate(image, UriKind.Absolute, out var uri) || (uri.Scheme != "https" && uri.Scheme != "http"))
                    {
                        continue;
                    }

                    attributes.TryGetValue("href", out var href);
                    int Size(string name) => int.TryParse(Regex.Match(href ?? string.Empty, $@"[?&]{name}=(\d+)").Groups[1].Value, out var n) ? n : 0;
                    var thumbnail = Text("turl");
                    result.Add(new WebImage
                    {
                        ImageUrl = image,
                        ThumbnailUrl = Uri.TryCreate(thumbnail, UriKind.Absolute, out _) ? thumbnail : image,
                        Width = Size("expw"),
                        Height = Size("exph"),
                        Title = Text("t"),
                        PageUrl = Text("purl")
                    });
                }
                catch (JsonException)
                {
                }
            }

            return result;
        }
    }
}
