using DSAMVVM.Core.Models;

namespace DSAMVVM.Core.Interfaces.Search
{
    /// <summary>
    /// Matches free-text queries against the searchable settings catalog.
    /// </summary>
    public interface ISettingsSearchService
    {
        /// <summary>
        /// All catalog entries, regardless of visibility gating.
        /// </summary>
        IReadOnlyList<SettingsSearchEntry> Entries { get; }

        /// <summary>
        /// Returns the best matching settings for <paramref name="query"/>, ranked most relevant first.
        /// Every whitespace-separated term in the query must match the entry for it to be returned.
        /// </summary>
        /// <param name="query">Free text typed by the user. Empty or whitespace returns no results.</param>
        /// <param name="includeDeveloper">Include entries flagged <see cref="SettingsSearchEntry.RequiresDevMode"/>.</param>
        /// <param name="includeAdmin">Include entries flagged <see cref="SettingsSearchEntry.RequiresAdminUnlock"/>.</param>
        /// <param name="maxResults">Maximum number of results to return.</param>
        IReadOnlyList<SettingsSearchEntry> Search(string? query, bool includeDeveloper, bool includeAdmin, int maxResults = 8);

        /// <summary>
        /// Exact, case-insensitive lookup of a deep-link token (e.g. <c>"tray"</c> or <c>"CardSystemTray"</c>)
        /// against <see cref="SettingsSearchEntry.DeepLinkAliases"/> and card anchors. No ranking or fuzzy matching,
        /// so a given link always resolves to the same card.
        /// </summary>
        /// <returns>The first catalog entry for the matched card, or null when nothing matches.</returns>
        SettingsSearchEntry? ResolveDeepLinkToken(string? token, bool includeDeveloper);
    }
}
