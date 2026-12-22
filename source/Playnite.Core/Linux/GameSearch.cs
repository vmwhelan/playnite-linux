using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Playnite.Linux
{
    /// <summary>Upstream's search window matching (SearchViewModel.MatchTextFilter and DefaultSearchContext's ordering).</summary>
    public static class GameSearch
    {
        private static readonly char[] splitter = { ' ' };
        private const double minimumSimilarity = 0.90;

        /// <summary>
        /// Whether <paramref name="filter"/> matches <paramref name="text"/>: nearly the same (Jaro-Winkler), the start
        /// of its words' initials ("gtav" for "Grand Theft Auto V"), or every word of the filter in some word of the text.
        /// </summary>
        public static bool Matches(string filter, string text, bool matchAcronym = true)
        {
            if (string.IsNullOrWhiteSpace(filter))
            {
                return true;
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            if (filter.GetJaroWinklerSimilarityIgnoreCase(text) >= minimumSimilarity)
            {
                return true;
            }

            if (filter.Length > text.Length)
            {
                return false;
            }

            if (matchAcronym && filter.IsStartOfStringAcronym(text))
            {
                return true;
            }

            var words = text.Split(splitter, StringSplitOptions.RemoveEmptyEntries);
            return filter.Split(splitter, StringSplitOptions.RemoveEmptyEntries)
                .All(part => words.Any(w => w.ContainsInvariantCulture(part, CompareOptions.IgnoreCase | CompareOptions.IgnoreSymbols | CompareOptions.IgnoreNonSpace)));
        }

        /// <summary>
        /// Games for a search: with nothing typed, the 20 played most recently; otherwise matching games, closest
        /// names first (then by name, installed first), at most 60. Hidden and uninstalled games only when asked.
        /// </summary>
        public static List<Game> Find(IEnumerable<Game> games, string term, bool includeHidden, bool includeUninstalled)
        {
            var candidates = games.Where(g => (includeHidden || !g.Hidden) && (includeUninstalled || g.IsInstalled));
            if (string.IsNullOrWhiteSpace(term))
            {
                return candidates.Where(g => g.LastActivity != null).OrderByDescending(g => g.LastActivity).Take(20).ToList();
            }

            term = term.Trim();
            return candidates.Where(g => Matches(term, g.Name))
                .OrderBy(g => (g.Name ?? string.Empty).GetLevenshteinDistanceIgnoreCase(term))
                .ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenByDescending(g => g.IsInstalled)
                .Take(60)
                .ToList();
        }
    }
}
