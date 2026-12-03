using DSAMVVM.MVVM.Model.Config;

namespace DSAMVVM.Core.Models
{
    /// <summary>
    /// A single rotating Home tip.
    /// </summary>
    /// <param name="Title">Short headline.</param>
    /// <param name="Body">One or two sentences.</param>
    /// <param name="Glyph">Segoe MDL2 glyph.</param>
    /// <param name="SettingsAnchor">Optional <c>app://settings/&lt;alias&gt;</c> token for the "Show me" button.</param>
    /// <param name="IsRelevant">Optional filter; tip is skipped when it returns false (e.g. feature already enabled).</param>
    public sealed record HomeTip(
        string Title,
        string Body,
        string Glyph,
        string? SettingsAnchor = null,
        Func<AppSettings, bool>? IsRelevant = null)
    {
        public bool HasAction => !string.IsNullOrWhiteSpace(SettingsAnchor);
    }
}
