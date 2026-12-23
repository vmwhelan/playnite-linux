using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite.Linux
{
    /// <summary>The newest release on GitHub, and whether it's newer than this build.</summary>
    public sealed class ReleaseInfo
    {
        public string Version { get; init; }
        public string Url { get; init; }
        public bool IsNewer { get; init; }
    }

    /// <summary>
    /// Asks GitHub for the project's latest release (one request to api.github.com, nothing about this PC is sent
    /// beyond what any web request carries). Playnite doesn't update itself: it says a release is out and links to it.
    /// </summary>
    public static class UpdateChecker
    {
        public const string LatestReleaseApi = "https://api.github.com/repos/vmwhelan/playnite-linux/releases/latest";

        private static readonly Lazy<HttpClient> client = new(() =>
        {
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Playnite-Linux");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return http;
        });

        /// <summary>The latest release compared with <paramref name="current"/> (this build's version by default).</summary>
        public static async Task<ReleaseInfo> CheckAsync(string current = null, HttpClient http = null, CancellationToken cancel = default)
        {
            var json = await (http ?? client.Value).GetStringAsync(LatestReleaseApi, cancel);
            return Parse(json, current ?? AppInfo.Version);
        }

        /// <summary>Reads GitHub's release JSON; null when it isn't one.</summary>
        public static ReleaseInfo Parse(string json, string current)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            var version = tag.GetString().TrimStart('v', 'V');
            var url = root.TryGetProperty("html_url", out var link) && link.ValueKind == JsonValueKind.String
                ? link.GetString()
                : AppInfo.RepositoryUrl + "/releases/latest";
            return new ReleaseInfo { Version = version, Url = url, IsNewer = IsNewer(version, current) };
        }

        /// <summary>
        /// Whether <paramref name="latest"/> is a later release than <paramref name="current"/>. Only the numbers count:
        /// "0.2.0-dev.3" (a build from source after 0.2.0) is 0.2.0. No current version counts as older than any release.
        /// </summary>
        public static bool IsNewer(string latest, string current)
        {
            var next = Numbers(latest);
            if (next == null)
            {
                return false;
            }

            var now = Numbers(current);
            return now == null || next > now;
        }

        private static Version Numbers(string version)
        {
            if (string.IsNullOrWhiteSpace(version))
            {
                return null;
            }

            var text = version.Trim().TrimStart('v', 'V');
            var end = text.IndexOfAny(new[] { '-', '+', ' ' });
            if (end >= 0)
            {
                text = text.Substring(0, end);
            }

            if (!text.Contains('.'))
            {
                text += ".0";
            }

            return System.Version.TryParse(text, out var parsed) ? parsed : null;
        }
    }
}
