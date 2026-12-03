using System.Windows;
using System.Windows.Controls;

namespace DSAMVVM.MVVM.View.Helpers
{
    /// <summary>
    /// Vertical two-child panel where the <b>second</b> child (primary content) always gets first claim on
    /// height, and the <b>first</b> child (optional content, shown on top) only receives what is genuinely spare.
    /// <list type="number">
    /// <item>Primary is measured with the full available height → its comfortable size.</item>
    /// <item>Spare = available − primary − <see cref="Spacing"/> − <see cref="Buffer"/>.</item>
    /// <item>Optional is measured within that spare height (pair with <see cref="FitOrHideHost"/> to hide it
    /// entirely when it can't fit).</item>
    /// </list>
    /// Used on Home so the rotating tip sits between Recent activity and the shortcuts without ever
    /// squeezing the shortcut tiles.
    /// </summary>
    public sealed class SpareSpacePanel : Panel
    {
        public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(
            nameof(Spacing), typeof(double), typeof(SpareSpacePanel),
            new FrameworkPropertyMetadata(12.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

        public static readonly DependencyProperty BufferProperty = DependencyProperty.Register(
            nameof(Buffer), typeof(double), typeof(SpareSpacePanel),
            new FrameworkPropertyMetadata(24.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

        /// <summary>Gap between the optional and primary child when the optional one is shown.</summary>
        public double Spacing
        {
            get => (double)GetValue(SpacingProperty);
            set => SetValue(SpacingProperty, value);
        }

        /// <summary>Breathing room that must remain free before any height is offered to the optional child.</summary>
        public double Buffer
        {
            get => (double)GetValue(BufferProperty);
            set => SetValue(BufferProperty, value);
        }

        private UIElement? Optional => InternalChildren.Count > 0 ? InternalChildren[0] : null;
        private UIElement? Primary => InternalChildren.Count > 1 ? InternalChildren[1] : null;

        private double _optionalHeight;

        protected override Size MeasureOverride(Size availableSize)
        {
            var primary = Primary;
            var optional = Optional;

            double width = availableSize.Width;
            double height = availableSize.Height;

            // 1. Compact size of the primary content: measured with unbounded height so stretchy children
            //    (e.g. tiles that grow toward a cap) report their natural, minimum comfortable height.
            primary?.Measure(new Size(width, double.PositiveInfinity));
            double primaryCompact = primary?.DesiredSize.Height ?? 0;

            // 2. Optional content gets what's left after the compact primary + spacing + buffer.
            _optionalHeight = 0;
            if (optional is not null && optional.Visibility != Visibility.Collapsed)
            {
                double spare = double.IsInfinity(height)
                    ? double.PositiveInfinity
                    : Math.Max(0, height - primaryCompact - Spacing - Buffer);

                optional.Measure(new Size(width, spare));
                _optionalHeight = optional.DesiredSize.Height;
            }

            double gap = _optionalHeight > 0 ? Spacing : 0;

            // 3. Primary is re-measured with everything below the optional content, so it can still grow
            //    into any remaining space.
            double primaryAvailable = double.IsInfinity(height)
                ? double.PositiveInfinity
                : Math.Max(0, height - _optionalHeight - gap);
            primary?.Measure(new Size(width, primaryAvailable));
            Size primarySize = primary?.DesiredSize ?? new Size(0, 0);

            double desiredWidth = Math.Max(primarySize.Width, optional?.DesiredSize.Width ?? 0);
            return new Size(desiredWidth, primarySize.Height + _optionalHeight + gap);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            double gap = _optionalHeight > 0 ? Spacing : 0;

            Optional?.Arrange(new Rect(0, 0, finalSize.Width, _optionalHeight));

            double primaryTop = _optionalHeight + gap;
            Primary?.Arrange(new Rect(0, primaryTop, finalSize.Width, Math.Max(0, finalSize.Height - primaryTop)));

            return finalSize;
        }
    }
}
