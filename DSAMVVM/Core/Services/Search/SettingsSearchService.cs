using DSAMVVM.Core.Models;

namespace DSAMVVM.Core.Services.Search
{
    /// <summary>
    /// Ranked, multi-term search over <see cref="SettingsSearchCatalog"/>. Pure logic with no UI dependencies.
    /// <para>
    /// Each entry's text is lower-cased and split into words once at construction, so a keystroke only
    /// performs comparisons. A linear scan is deliberate: the catalog is tiny, and the scoring needs
    /// substring matches that a prefix structure (e.g. a trie) can't answer on its own.
    /// </para>
    /// </summary>
    public sealed class SettingsSearchService : ISettingsSearchService
    {
        // Per-term scores; the best-matching field wins for each term and term scores are summed.
        private const int LabelPrefix = 100;
        private const int LabelWordPrefix = 70;
        private const int LabelContains = 50;
        private const int KeywordPrefix = 40;
        private const int KeywordContains = 20;
        private const int CardTitleMatch = 25;
        private const int CategoryMatch = 10;

        // Terms shorter than this only match word prefixes; "a" would otherwise "contain"-match nearly everything.
        private const int MinContainsTermLength = 2;

        private static readonly char[] WordSeparators =
            [' ', '-', '_', '/', '(', ')', '&', '.', ',', '·'];

        /// <summary>
        /// Lower-cased, pre-split view of an entry, built once.
        /// </summary>
        private sealed class IndexedEntry(SettingsSearchEntry entry)
        {
            public SettingsSearchEntry Entry { get; } = entry;
            public string Label { get; } = entry.Label.ToLowerInvariant();
            public string[] LabelWords { get; } = SplitWords(entry.Label);
            public string[] Keywords { get; } = entry.Keywords.Select(k => k.ToLowerInvariant()).ToArray();
            public string[] KeywordWords { get; } = entry.Keywords.SelectMany(SplitWords).Distinct().ToArray();
            public string[] CardTitleWords { get; } = SplitWords(entry.CardTitle);
            public string[] CategoryWords { get; } = SplitWords(entry.CategoryTitle);
        }

        private readonly IndexedEntry[] _index;

        // Deep-link token (alias or anchor) -> first catalog entry for that card. First registration wins.
        private readonly Dictionary<string, SettingsSearchEntry> _deepLinks = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<SettingsSearchEntry> Entries { get; }

        public SettingsSearchService() : this(SettingsSearchCatalog.Entries) { }

        /// <summary>
        /// Creates a service over a custom entry list (useful for tests).
        /// </summary>
        public SettingsSearchService(IReadOnlyList<SettingsSearchEntry> entries)
        {
            Entries = entries ?? throw new ArgumentNullException(nameof(entries));
            _index = entries.Select(e => new IndexedEntry(e)).ToArray();

            foreach (var entry in entries)
            {
                _deepLinks.TryAdd(entry.Anchor, entry);
                foreach (var alias in entry.DeepLinkAliases ?? [])
                {
                    _deepLinks.TryAdd(alias, entry);
                }
            }
        }

        public SettingsSearchEntry? ResolveDeepLinkToken(string? token, bool includeDeveloper)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;
            if (!_deepLinks.TryGetValue(token.Trim(), out var entry)) return null;

            // Developer cards are hidden unless dev mode is on; let the caller fall back instead of
            // pointing at a section that isn't in the category list.
            return entry.RequiresDevMode && !includeDeveloper ? null : entry;
        }

        public IReadOnlyList<SettingsSearchEntry> Search(string? query, bool includeDeveloper, bool includeAdmin, int maxResults = 8)
        {
            if (string.IsNullOrWhiteSpace(query) || maxResults <= 0) return [];

            var terms = query.ToLowerInvariant()
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (terms.Length == 0) return [];

            var scored = new List<(SettingsSearchEntry Entry, int Score, int Index)>();

            for (int i = 0; i < _index.Length; i++)
            {
                var indexed = _index[i];
                if (indexed.Entry.RequiresDevMode && !includeDeveloper) continue;
                if (indexed.Entry.RequiresAdminUnlock && !includeAdmin) continue;

                int total = 0;
                bool allTermsMatched = true;

                foreach (var term in terms)
                {
                    int termScore = ScoreTerm(indexed, term);
                    if (termScore == 0)
                    {
                        allTermsMatched = false;
                        break;
                    }
                    total += termScore;
                }

                if (allTermsMatched)
                {
                    scored.Add((indexed.Entry, total, i));
                }
            }

            return scored
                .OrderByDescending(s => s.Score)
                .ThenBy(s => s.Index)
                .Take(maxResults)
                .Select(s => s.Entry)
                .ToList();
        }

        /// <summary>
        /// Scores one lower-cased query term against an entry; 0 means no match.
        /// </summary>
        private static int ScoreTerm(IndexedEntry e, string term)
        {
            bool allowContains = term.Length >= MinContainsTermLength;

            // Label
            if (e.Label.StartsWith(term, StringComparison.Ordinal)) return LabelPrefix; // Best possible.

            int best = 0;
            if (AnyStartsWith(e.LabelWords, term))
            {
                best = LabelWordPrefix;
            }
            else if (allowContains && e.Label.Contains(term, StringComparison.Ordinal))
            {
                best = LabelContains;
            }

            // Keywords (whole phrase prefix, or any word within a keyword)
            if (best < KeywordPrefix)
            {
                if (AnyStartsWith(e.Keywords, term) || AnyStartsWith(e.KeywordWords, term))
                {
                    best = KeywordPrefix;
                }
                else if (allowContains && AnyContains(e.Keywords, term))
                {
                    best = KeywordContains;
                }
            }

            // Card title / category
            if (best < CardTitleMatch && AnyStartsWith(e.CardTitleWords, term))
            {
                best = CardTitleMatch;
            }
            if (best < CategoryMatch && AnyStartsWith(e.CategoryWords, term))
            {
                best = CategoryMatch;
            }

            return best;
        }

        private static string[] SplitWords(string text) =>
            text.ToLowerInvariant().Split(WordSeparators, StringSplitOptions.RemoveEmptyEntries);

        private static bool AnyStartsWith(string[] words, string term)
        {
            foreach (var word in words)
            {
                if (word.StartsWith(term, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static bool AnyContains(string[] values, string term)
        {
            foreach (var value in values)
            {
                if (value.Contains(term, StringComparison.Ordinal)) return true;
            }
            return false;
        }
    }
}
