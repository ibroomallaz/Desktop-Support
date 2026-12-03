using DSAMVVM.Core.Models;
using DSAMVVM.MVVM.Model.Config;
using DSAMVVM.MVVM.View.Resources;
using SharpHook.Data;

namespace DSAMVVM.Core.Services.UI
{
    /// <summary>
    /// Hand-maintained list of rotating Home tips.
    /// <para>
    /// <see cref="HomeTip.SettingsAnchor"/> values must be deep-link aliases defined in
    /// <see cref="Search.SettingsSearchCatalog"/> (they are routed via <c>app://settings/&lt;alias&gt;</c>).
    /// Use <see cref="HomeTip.IsRelevant"/> to hide tips that don't apply to the current settings.
    /// </para>
    /// </summary>
    public static class HomeTipsCatalog
    {
        public static IReadOnlyList<HomeTip> All { get; } =
        [
            // ---------------- Searching ----------------
            new("Quick Search from anywhere",
                "Double-tap {QuickSearchKey} to open Quick Search, even when the app is in the background.",
                Glyphs.Keyboard, "quicksearch",
                s => s.QuickSearch.Enabled),
            new("Turn on Quick Search",
                "Enable double-tap Quick Search to look up users and devices from anywhere in Windows.",
                Glyphs.Keyboard, "quicksearch",
                s => !s.QuickSearch.Enabled),
            new("Tune your Quick Search key",
                "You can change which key opens Quick Search and how fast the double-tap needs to be.",
                Glyphs.Keyboard, "quicksearch",
                s => s.QuickSearch.Enabled),
            new("Quick Search covers Entra",
                "Quick Search finds Entra users and devices too, not just Active Directory.",
                Glyphs.Entra, null,
                s => s.QuickSearch.Enabled),
            new("Jump back in",
                "Recent activity chips on Home take you straight back to a recent lookup.",
                Glyphs.History),
            new("Manage search history",
                "Choose how many recent searches are kept, or clear your history.",
                Glyphs.History, "history"),

            // ---------------- Settings ----------------
            new("Search your settings",
                "While on Settings, type in the top search bar to jump to any option. Press Esc to clear it.",
                Glyphs.Search),
            new("Different text size per tab",
                "Each search tab (User, Computer, Group, Entra) can have its own text size.",
                Glyphs.Font, "typography"),

            // ---------------- Window & layout ----------------
            new("Make it your size",
                "Drag any edge to resize the window, or double-click the title bar to maximize.",
                Glyphs.Resize),
            new("Reset the window size",
                "Right-click the maximize button to restore the window to its default size.",
                Glyphs.ChromeRestore, "window"),
            new("Window lost off screen?",
                "Right-click the app on the taskbar and choose Reset window position to bring it back.",
                Glyphs.ChromeRestore),
            new("Snap it into place",
                "Use Win + Arrow keys to snap the window to the side of your screen.",
                Glyphs.Resize),
            new("Opens where you left it",
                "The app remembers its size and position. You can turn this off in Settings.",
                Glyphs.ChromeRestore, "window",
                s => s.Ui.Window?.RememberPlacement ?? true),
            new("More room for results",
                "Collapse the sidebar with the menu button, or have it start collapsed every time.",
                Glyphs.GlobalNav, "sidebar"),

            // ---------------- Home ----------------
            new("Make Home yours",
                "Click Customize above your shortcuts to rearrange or remove them.",
                Glyphs.Star),
            new("Add your own shortcuts",
                "Create custom shortcuts with your own icon and color in Settings.",
                Glyphs.Add, "shortcuts"),
            new("Not a cat person?",
                "You can hide the ServiceMeow mascot from Home in Settings.",
                Glyphs.Settings, "mascot",
                s => s.Ui.ServiceMeow.Enabled),

            // ---------------- Background & tray ----------------
            new("Always ready in the tray",
                "Keep the app running in the system tray so Quick Search is always available.",
                Glyphs.Pin, "tray",
                s => !s.Ui.Tray.EnableTrayIcon),
            new("Close to tray",
                "Make the X button minimize to the tray instead of exiting the app.",
                Glyphs.ChromeClose, "tray",
                s => s.Ui.Tray.EnableTrayIcon && !s.Ui.Tray.CloseToTray),

            // ---------------- Help & feedback ----------------
            new("Tell us what you think",
                "Use the warning button in the title bar to report a bug, request a feature, or leave a note.",
                Glyphs.Warning),
            new("Try features early",
                "Opt in to pre-release builds to get new features before everyone else.",
                Glyphs.Sync, "updates",
                s => !s.Updates.EnablePreReleaseChannel),
            new("Reporting a problem?",
                "Open the logs folder from Settings and attach the latest log to your report.",
                Glyphs.Folder, "logs"),

            // ---------------- Links ----------------
            new("Pick your Links start page",
                "Choose whether Links opens your last viewed team or a specific team.",
                Glyphs.Links, "links-mode"),
        ];

        /// <summary>
        /// Tips that apply to the given settings, with placeholders (e.g. <c>{QuickSearchKey}</c>) filled in.
        /// </summary>
        public static IReadOnlyList<HomeTip> ForSettings(AppSettings settings)
        {
            string key = DescribeKey(settings.QuickSearch.ModifierKeyCode);

            return
            [
                .. All
                    .Where(t => t.IsRelevant?.Invoke(settings) ?? true)
                    .Select(t => t.Body.Contains("{QuickSearchKey}")
                        ? t with { Body = t.Body.Replace("{QuickSearchKey}", key) }
                        : t)
            ];
        }

        private static string DescribeKey(KeyCode key) => key switch
        {
            KeyCode.VcLeftControl => "Left Ctrl",
            KeyCode.VcRightControl => "Right Ctrl",
            KeyCode.VcLeftAlt => "Left Alt",
            KeyCode.VcRightAlt => "Right Alt",
            KeyCode.VcLeftShift => "Left Shift",
            KeyCode.VcRightShift => "Right Shift",
            _ => "your Quick Search key"
        };
    }
}
