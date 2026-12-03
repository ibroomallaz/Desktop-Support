using DSAMVVM.Core.Enums;
using DSAMVVM.Core.Models;

namespace DSAMVVM.Core.Services.Search
{
    /// <summary>
    /// Hand-maintained index of searchable settings.
    /// <para>
    /// When adding or renaming a setting in <c>SettingsView.xaml</c>, update this list.
    /// <see cref="SettingsSearchEntry.Anchor"/> must match an existing card <c>x:Name</c>.
    /// Order matters: it is the tie-breaker when two entries score equally.
    /// </para>
    /// <para>
    /// <see cref="SettingsSearchEntry.DeepLinkAliases"/> back <c>app://settings/&lt;token&gt;</c> links. Treat them as
    /// a public contract: add freely, but removing or moving one changes where existing links/shortcuts land.
    /// </para>
    /// </summary>
    public static class SettingsSearchCatalog
    {
        private const string TrayHint = "Requires: Enable System Tray Icon";
        private const string QuickSearchHint = "Requires: Enable Double-Tap Quick Search";
        private const string PerTabHint = "Requires: Enable per-tab search size";

        public static IReadOnlyList<SettingsSearchEntry> Entries { get; } =
        [
            // ---------------- Appearance & Interface ----------------
            new("History size", "Search History", SettingsCategory.Appearance, "CardSearchHistory",
                ["history", "recent", "search history", "max", "limit", "clear"],
                DeepLinkAliases: ["history", "searchhistory"]),

            new("Default search text size", "Search Text", SettingsCategory.Appearance, "CardSearchTypography",
                ["font", "font size", "text size", "typography", "scaling", "zoom", "bigger", "smaller"],
                DeepLinkAliases: ["searchtext", "typography", "fontsize", "font", "scaling", "fontscaling"]),
            new("Custom text size", "Search Text", SettingsCategory.Appearance, "CardSearchTypography",
                ["font", "font size", "slider", "points", "pt", "custom"]),
            new("Per-tab search text sizes", "Search Text", SettingsCategory.Appearance, "CardSearchTypography",
                ["font", "override", "per view", "per tab", "user", "computer", "group", "entra"], ParentHint: PerTabHint),

            new("Sidebar collapsed by default", "Sidebar Navigation", SettingsCategory.Appearance, "CardSidebar",
                ["sidebar", "navigation", "nav", "collapse", "compact", "menu"],
                DeepLinkAliases: ["sidebar"]),

            new("Remember window size and position", "Window", SettingsCategory.Appearance, "CardWindow",
                ["window", "size", "position", "resize", "remember", "maximize", "startup", "location", "bounds"],
                DeepLinkAliases: ["window", "windowsize", "resize"]),
            new("Reset to default size", "Window", SettingsCategory.Appearance, "CardWindow",
                ["window", "size", "reset", "default", "restore", "resize", "too big", "too small", "off screen"]),

            new("Enable System Tray Icon", "System Tray", SettingsCategory.Appearance, "CardSystemTray",
                ["tray", "notification area", "taskbar", "icon", "background"],
                DeepLinkAliases: ["tray", "systemtray", "minimizetotray"]),
            new("Minimize window to Tray", "System Tray", SettingsCategory.Appearance, "CardSystemTray",
                ["tray", "minimize", "hide", "taskbar"], ParentHint: TrayHint),
            new("Close button (X) minimizes to Tray", "System Tray", SettingsCategory.Appearance, "CardSystemTray",
                ["tray", "close", "exit", "x button", "hide"], ParentHint: TrayHint),

            new("Show ServiceMeow Mascot on Home Dashboard", "Support Mascot (ServiceMeow)", SettingsCategory.Appearance, "CardServiceMeow",
                ["mascot", "servicemeow", "cat", "pet", "home", "dashboard"],
                DeepLinkAliases: ["mascot", "servicemeow"]),
            new("Show tips on Home", "Support Mascot (ServiceMeow)", SettingsCategory.Appearance, "CardServiceMeow",
                ["tips", "did you know", "hints", "help", "home", "dashboard", "rotating"],
                DeepLinkAliases: ["tips", "hometips"]),

            // ---------------- Quick Search (Overlay) ----------------
            new("Enable Double-Tap Quick Search", "Quick Search (Overlay)", SettingsCategory.QuickSearch, "CardQuickSearch",
                ["quick search", "overlay", "hotkey", "shortcut", "double tap", "global"],
                DeepLinkAliases: ["quicksearch", "overlay", "hotkey", "doubletap"]),
            new("Double-Tap Key", "Quick Search (Overlay)", SettingsCategory.QuickSearch, "CardQuickSearch",
                ["hotkey", "shortcut", "modifier", "ctrl", "shift", "alt", "key"], ParentHint: QuickSearchHint),
            new("Double-Tap Speed", "Quick Search (Overlay)", SettingsCategory.QuickSearch, "CardQuickSearch",
                ["speed", "delay", "threshold", "timing", "ms", "milliseconds"], ParentHint: QuickSearchHint),

            // ---------------- Data & Links ----------------
            new("Department data location", "Data Management", SettingsCategory.DataAndLinks, "CardDataManagement",
                ["department", "dept", "data source", "override", "path", "url", "file", "location"],
                DeepLinkAliases: ["data", "department", "dept", "links-data", "datalocation"]),
            new("Links data location", "Data Management", SettingsCategory.DataAndLinks, "CardDataManagement",
                ["links", "data source", "override", "path", "url", "file", "location"]),

            new("Links start mode", "Links Start Mode", SettingsCategory.DataAndLinks, "CardLinksStartMode",
                ["links", "start", "last viewed", "team", "default team"],
                DeepLinkAliases: ["links-mode", "linksmode", "startmode", "override"]),
            new("Override team", "Links Start Mode", SettingsCategory.DataAndLinks, "CardLinksStartMode",
                ["links", "team", "specific team", "default team"], ParentHint: "Requires: Start with a specific team"),

            new("Home dashboard shortcuts", "Home Dashboard Shortcuts", SettingsCategory.DataAndLinks, "CardHomeShortcuts",
                ["shortcuts", "home", "dashboard", "cards", "reorder", "color", "remove"],
                DeepLinkAliases: ["shortcuts", "quickshortcuts", "customshortcuts"]),
            new("Add custom shortcut", "Home Dashboard Shortcuts", SettingsCategory.DataAndLinks, "CardHomeShortcuts",
                ["shortcuts", "new", "custom", "url", "link", "icon"]),
            new("Reset shortcuts to defaults", "Home Dashboard Shortcuts", SettingsCategory.DataAndLinks, "CardHomeShortcuts",
                ["shortcuts", "reset", "defaults", "restore"]),

            // ---------------- System & Maintenance ----------------
            new("Opt-in to Pre-Release Channels", "Application Updates", SettingsCategory.SystemAndMaintenance, "CardUpdates",
                ["updates", "update", "prerelease", "pre-release", "beta", "preview", "channel"],
                DeepLinkAliases: ["updates", "update", "prerelease", "channels"]),

            new("Log level", "Logs", SettingsCategory.SystemAndMaintenance, "CardLogs",
                ["logs", "logging", "debug", "verbose", "diagnostics", "level"],
                DeepLinkAliases: ["logs", "log", "logging", "logretention"]),
            new("Log retention", "Logs", SettingsCategory.SystemAndMaintenance, "CardLogs",
                ["logs", "logging", "retention", "days", "cleanup", "keep"]),
            new("Open logs folder", "Logs", SettingsCategory.SystemAndMaintenance, "CardLogs",
                ["logs", "folder", "files", "explorer", "diagnostics"]),

            new("Export settings", "Backup & Transfer", SettingsCategory.SystemAndMaintenance, "CardBackup",
                ["export", "backup", "save", "transfer", "share", "copy", "json", "settings file"],
                DeepLinkAliases: ["backup", "export"]),
            new("Import settings", "Backup & Transfer", SettingsCategory.SystemAndMaintenance, "CardBackup",
                ["import", "restore", "load", "transfer", "share", "copy", "json", "settings file"],
                DeepLinkAliases: ["import"]),

            new("Reset to Factory Defaults", "Reset", SettingsCategory.SystemAndMaintenance, "CardReset",
                ["reset", "factory", "defaults", "restore", "clear"],
                DeepLinkAliases: ["reset", "factory"]),
            new("Enable Admin Panel", "Reset", SettingsCategory.SystemAndMaintenance, "CardReset",
                ["admin", "administration", "panel"], RequiresAdminUnlock: true),

            // ---------------- Developer Settings ----------------
            new("Enable JSON Admin", "Administration & Source Overrides", SettingsCategory.Developer, "CardDevTools",
                ["admin", "json", "unlock", "developer"], RequiresDevMode: true,
                DeepLinkAliases: ["developer", "dev", "devtools"]),
            new("Show Admin in Navigation Bar", "Administration & Source Overrides", SettingsCategory.Developer, "CardDevTools",
                ["admin", "navigation", "nav", "sidebar"], ParentHint: "Requires: Enable JSON Admin", RequiresDevMode: true),
            new("Use Internal Testing Sources", "Administration & Source Overrides", SettingsCategory.Developer, "CardDevTools",
                ["updates", "feed", "internal", "testing", "source", "developer"], RequiresDevMode: true),

            new("Status bar test triggers", "Status Bar & Notification Activators", SettingsCategory.Developer, "CardDevStatusTests",
                ["status bar", "notification", "warning", "error", "info", "sticky", "test", "developer"], RequiresDevMode: true,
                DeepLinkAliases: ["statustests", "statusbar"])
        ];
    }
}
