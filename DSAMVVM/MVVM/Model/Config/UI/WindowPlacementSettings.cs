using Newtonsoft.Json;

namespace DSAMVVM.MVVM.Model.Config.UI
{
    /// <summary>
    /// Persisted main window placement, as reported by Win32 <c>GetWindowPlacement</c>.
    /// <para>
    /// The <c>Normal*</c> values are the restored (non-maximized) window rectangle in physical pixels,
    /// in Windows "workspace" coordinates (<c>WINDOWPLACEMENT.rcNormalPosition</c>). They are only
    /// meaningful to <see cref="View.Helpers.WindowPlacementHelper"/>; null means "use the defaults".
    /// </para>
    /// </summary>
    public sealed class WindowPlacementSettings
    {
        // Logical (DIP) sizes used by the window itself.
        [JsonIgnore] public const double MinWidth = 760;
        [JsonIgnore] public const double MinHeight = 560;
        [JsonIgnore] public const double DefaultWidth = 920;
        [JsonIgnore] public const double DefaultHeight = 600;

        /// <summary>
        /// When true, the last size/position is restored on launch; when false the window always opens
        /// at the default size, centered. Placement is still captured so re-enabling picks up the latest.
        /// </summary>
        public bool RememberPlacement { get; set; } = true;

        public int? NormalLeft { get; set; }
        public int? NormalTop { get; set; }
        public int? NormalRight { get; set; }
        public int? NormalBottom { get; set; }
        public bool IsMaximized { get; set; }

        [JsonIgnore]
        public bool HasBounds =>
            NormalLeft.HasValue && NormalTop.HasValue && NormalRight.HasValue && NormalBottom.HasValue
            && NormalRight > NormalLeft && NormalBottom > NormalTop;

        /// <summary>Forget saved placement so the next launch uses the default size.</summary>
        public void Reset()
        {
            NormalLeft = NormalTop = NormalRight = NormalBottom = null;
            IsMaximized = false;
        }

        public void Normalize()
        {
            // An inverted or empty rect is unusable; drop it rather than restore something odd.
            if (!HasBounds && (NormalLeft.HasValue || NormalTop.HasValue || NormalRight.HasValue || NormalBottom.HasValue))
            {
                Reset();
            }
        }
    }
}
