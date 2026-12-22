using Playnite.SDK.Models;
using System.Collections.Generic;
using System.Linq;

namespace Playnite.Linux
{
    /// <summary>Upstream's tray menu games (GamesEditor.QuickLaunchItems / FavoriteQuickLaunchItems).</summary>
    public static class QuickLaunch
    {
        /// <summary>Installed games played most recently, at most <paramref name="count"/> (0 turns the list off).</summary>
        public static List<Game> Recent(IEnumerable<Game> games, int count, bool showHidden) =>
            count <= 0
                ? new List<Game>()
                : games.Where(g => g.LastActivity != null && g.IsInstalled && (showHidden || !g.Hidden))
                    .OrderByDescending(g => g.LastActivity)
                    .Take(count)
                    .ToList();

        /// <summary>Installed favorites, by name.</summary>
        public static List<Game> Favorites(IEnumerable<Game> games, bool showHidden) =>
            games.Where(g => g.Favorite && g.IsInstalled && (showHidden || !g.Hidden))
                .OrderBy(g => g.Name, System.StringComparer.CurrentCultureIgnoreCase)
                .ToList();
    }
}
