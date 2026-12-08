using System.Windows;
using System.Windows.Media;

namespace DSAMVVM.MVVM.View.Resources
{
    // Attached properties consumed by button templates (e.g. Button.FlowDoc) so
    // variants can be expressed as plain Style setters instead of new templates.
    public static class ButtonAssist
    {
        // Optional Segoe MDL2 glyph shown before the button content.
        public static readonly DependencyProperty GlyphProperty =
            DependencyProperty.RegisterAttached(
                "Glyph",
                typeof(string),
                typeof(ButtonAssist),
                new FrameworkPropertyMetadata(null));

        public static void SetGlyph(DependencyObject obj, string? value) => obj.SetValue(GlyphProperty, value);
        public static string? GetGlyph(DependencyObject obj) => (string?)obj.GetValue(GlyphProperty);

        public static readonly DependencyProperty CornerRadiusProperty =
            DependencyProperty.RegisterAttached(
                "CornerRadius",
                typeof(CornerRadius),
                typeof(ButtonAssist),
                new FrameworkPropertyMetadata(new CornerRadius(6)));

        public static void SetCornerRadius(DependencyObject obj, CornerRadius value) => obj.SetValue(CornerRadiusProperty, value);
        public static CornerRadius GetCornerRadius(DependencyObject obj) => (CornerRadius)obj.GetValue(CornerRadiusProperty);

        public static readonly DependencyProperty HoverBackgroundProperty =
            DependencyProperty.RegisterAttached(
                "HoverBackground",
                typeof(Brush),
                typeof(ButtonAssist),
                new FrameworkPropertyMetadata(null));

        public static void SetHoverBackground(DependencyObject obj, Brush? value) => obj.SetValue(HoverBackgroundProperty, value);
        public static Brush? GetHoverBackground(DependencyObject obj) => (Brush?)obj.GetValue(HoverBackgroundProperty);

        public static readonly DependencyProperty HoverForegroundProperty =
            DependencyProperty.RegisterAttached(
                "HoverForeground",
                typeof(Brush),
                typeof(ButtonAssist),
                new FrameworkPropertyMetadata(null));

        public static void SetHoverForeground(DependencyObject obj, Brush? value) => obj.SetValue(HoverForegroundProperty, value);
        public static Brush? GetHoverForeground(DependencyObject obj) => (Brush?)obj.GetValue(HoverForegroundProperty);

        public static readonly DependencyProperty HoverBorderBrushProperty =
            DependencyProperty.RegisterAttached(
                "HoverBorderBrush",
                typeof(Brush),
                typeof(ButtonAssist),
                new FrameworkPropertyMetadata(null));

        public static void SetHoverBorderBrush(DependencyObject obj, Brush? value) => obj.SetValue(HoverBorderBrushProperty, value);
        public static Brush? GetHoverBorderBrush(DependencyObject obj) => (Brush?)obj.GetValue(HoverBorderBrushProperty);

        public static readonly DependencyProperty PressedBackgroundProperty =
            DependencyProperty.RegisterAttached(
                "PressedBackground",
                typeof(Brush),
                typeof(ButtonAssist),
                new FrameworkPropertyMetadata(null));

        public static void SetPressedBackground(DependencyObject obj, Brush? value) => obj.SetValue(PressedBackgroundProperty, value);
        public static Brush? GetPressedBackground(DependencyObject obj) => (Brush?)obj.GetValue(PressedBackgroundProperty);
    }
}
