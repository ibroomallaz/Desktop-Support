using DSAMVVM.Core.Enums;

namespace DSAMVVM.Core.Models
{
    /// <summary>
    /// Describes a single searchable setting and the Settings view card that hosts it.
    /// </summary>
    /// <param name="Label">User-facing name of the setting, matching the on-screen label where possible.</param>
    /// <param name="CardTitle">Title of the card that contains the setting.</param>
    /// <param name="Category">Settings category (section) the card lives in.</param>
    /// <param name="Anchor">The card's <c>x:Name</c> in <c>SettingsView.xaml</c>, used to scroll to and flash it.</param>
    /// <param name="Keywords">Extra synonyms and terms that should also match this setting.</param>
    /// <param name="ParentHint">Shown when the setting is only visible after enabling a parent option.</param>
    /// <param name="RequiresDevMode">Only included in results when developer settings are enabled.</param>
    /// <param name="RequiresAdminUnlock">Only included in results when the admin panel has been unlocked.</param>
    /// <param name="DeepLinkAliases">
    /// Exact tokens that resolve <c>app://settings/&lt;token&gt;</c> and <c>--section &lt;token&gt;</c> to this card.
    /// Kept separate from <see cref="Keywords"/> so tuning search never changes where an existing link lands.
    /// Only needed on one entry per card.
    /// </param>
    public sealed record SettingsSearchEntry(
        string Label,
        string CardTitle,
        SettingsCategory Category,
        string Anchor,
        string[] Keywords,
        string? ParentHint = null,
        bool RequiresDevMode = false,
        bool RequiresAdminUnlock = false,
        string[]? DeepLinkAliases = null)
    {
        /// <summary>
        /// Display title of <see cref="Category"/> (e.g. "Appearance &amp; Interface").
        /// </summary>
        public string CategoryTitle => Category switch
        {
            SettingsCategory.Appearance => "Appearance & Interface",
            SettingsCategory.QuickSearch => "Quick Search (Overlay)",
            SettingsCategory.DataAndLinks => "Data & Links",
            SettingsCategory.SystemAndMaintenance => "System & Maintenance",
            SettingsCategory.Developer => "Developer Settings",
            _ => Category.ToString()
        };

        /// <summary>
        /// Secondary breadcrumb text, e.g. "System Tray · Appearance &amp; Interface".
        /// </summary>
        public string Breadcrumb => $"{CardTitle} · {CategoryTitle}";

        public bool HasParentHint => !string.IsNullOrWhiteSpace(ParentHint);

        // Shown by an editable ComboBox when an item is selected; keep it as the label.
        public override string ToString() => Label;
    }
}
