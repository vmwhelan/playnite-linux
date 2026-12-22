using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;

namespace Playnite
{
    /// <summary>
    /// Linux port: replaces System.Configuration's App.config/Common.config
    /// appSettings. Defaults below, overridable by playnite.config.json next to
    /// the executable.
    /// </summary>
    public static class AppConfig
    {
        private static readonly Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase)
        {
            // Upstream's services (addon database, update feed) serve Windows addons and
            // builds, so this fork runs offline unless configured otherwise.
            ["ServicesUrl"] = "",
            ["UpdateUrl"] = "",
            // Windows Playnite's add-on catalog, read only when the add-on browser is opened (packages are
            // checked before installing, since most of its add-ons are made for Windows).
            ["AddonCatalogUrl"] = "https://api.playnite.link/api",
            ["DocsRootUrl"] = "https://api.playnite.link/docs/",
            ["UpdateBranch"] = "stable",
            ["ThrowAllErrors"] = "False",
            ["OfflineMode"] = "True",
            ["AppBranch"] = "linux",
        };

        static AppConfig()
        {
            var path = Path.Combine(AppContext.BaseDirectory, "playnite.config.json");
            if (File.Exists(path))
            {
                var overrides = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(path));
                foreach (var pair in overrides ?? new Dictionary<string, string>())
                {
                    values[pair.Key] = pair.Value;
                }
            }
        }

        public static string Get(string key)
        {
            return values.TryGetValue(key, out var value) ? value : null;
        }
    }
}
