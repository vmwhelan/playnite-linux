using System;
using Playnite.Database;
using Playnite.SDK.Models;
using System.Collections.Generic;
using System.Linq;

namespace Playnite.Libraries
{
    /// <summary>
    /// Upstream's sorting name autofill: "The Witcher 3" sorts as "Witcher 03", and so on,
    /// using upstream's SortableNameConverter.
    /// </summary>
    public static class SortingNames
    {
        public static readonly IReadOnlyList<string> DefaultArticles = new[] { "A", "An", "The" };

        /// <summary>Sets a sorting name on games that have none, where it differs from the name. Returns how many changed.</summary>
        public static int FillMissing(GameDatabase database, IEnumerable<string> articles, IEnumerable<Game> games = null)
        {
            var converter = new SortableNameConverter(articles ?? DefaultArticles, batchOperation: true);
            var changed = new List<Game>();
            foreach (var game in (games ?? database.Games).Where(a => a.SortingName.IsNullOrWhiteSpace() && !a.Name.IsNullOrWhiteSpace()).ToList())
            {
                var sortingName = converter.Convert(game.Name);
                if (!sortingName.IsNullOrWhiteSpace() && sortingName != game.Name)
                {
                    game.SortingName = sortingName;
                    changed.Add(game);
                }
            }

            if (changed.Count > 0)
            {
                using (database.Games.BufferedUpdate())
                {
                    foreach (var game in changed)
                    {
                        database.Games.Update(game);
                    }
                }
            }

            return changed.Count;
        }
    }
}
