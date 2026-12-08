namespace DSAMVVM.Core.Utilities
{
    /// <summary>
    /// Colours for outgoing HTML email (e.g. feedback nominations). Email clients can't
    /// read WPF resources, so these are CSS hex strings kept in one place rather than
    /// inlined in markup. Light palette: emails render on a white background.
    /// </summary>
    public static class EmailPalette
    {
        public const string Text      = "#1E293B";
        public const string TextStrong = "#0F172A";
        public const string Label     = "#475569";
        public const string Accent    = "#AB0520";
        public const string QuoteBg   = "#F8FAFC";
    }
}
