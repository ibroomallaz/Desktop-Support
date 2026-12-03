using System.Windows;
using System.Windows.Controls;

namespace DSAMVVM.MVVM.View.Helpers
{
    /// <summary>
    /// Grid of equal-size tiles whose column count follows the available width.
    /// <list type="bullet">
    /// <item>Columns = as many as fit at <see cref="MinTileWidth"/>, preferring a count that divides the item
    /// count evenly (6 items → 1/2/3/6 columns) so the last row is never left with a lone tile.</item>
    /// <item>Rows share the available height but never exceed <see cref="MaxTileHeight"/>; spare height is
    /// left empty below the tiles instead of stretching them.</item>
    /// <item>Tiles never exceed <see cref="MaxTileWidth"/>; with few items on a wide window they left-align.</item>
    /// </list>
    /// Sizes include each child's Margin.
    /// </summary>
    public sealed class ResponsiveTileGrid : Panel
    {
        public static readonly DependencyProperty MinTileWidthProperty = DependencyProperty.Register(
            nameof(MinTileWidth), typeof(double), typeof(ResponsiveTileGrid),
            new FrameworkPropertyMetadata(170.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

        public static readonly DependencyProperty MaxTileWidthProperty = DependencyProperty.Register(
            nameof(MaxTileWidth), typeof(double), typeof(ResponsiveTileGrid),
            new FrameworkPropertyMetadata(360.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

        public static readonly DependencyProperty MaxTileHeightProperty = DependencyProperty.Register(
            nameof(MaxTileHeight), typeof(double), typeof(ResponsiveTileGrid),
            new FrameworkPropertyMetadata(80.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

        public static readonly DependencyProperty ReservedHeightProperty = DependencyProperty.Register(
            nameof(ReservedHeight), typeof(double), typeof(ResponsiveTileGrid),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

        /// <summary>
        /// Height to leave free for content stacked below the grid (e.g. an "add" button) when sharing
        /// the available height between rows.
        /// </summary>
        public double ReservedHeight
        {
            get => (double)GetValue(ReservedHeightProperty);
            set => SetValue(ReservedHeightProperty, value);
        }

        /// <summary>Narrowest a tile may get before dropping a column.</summary>
        public double MinTileWidth
        {
            get => (double)GetValue(MinTileWidthProperty);
            set => SetValue(MinTileWidthProperty, value);
        }

        /// <summary>Widest a tile may get; extra width is left empty on the right.</summary>
        public double MaxTileWidth
        {
            get => (double)GetValue(MaxTileWidthProperty);
            set => SetValue(MaxTileWidthProperty, value);
        }

        /// <summary>Tallest a row may get, however much height is available.</summary>
        public double MaxTileHeight
        {
            get => (double)GetValue(MaxTileHeightProperty);
            set => SetValue(MaxTileHeightProperty, value);
        }

        private int _columns = 1;
        private double _tileWidth;
        private double _rowHeight;

        protected override Size MeasureOverride(Size availableSize)
        {
            int count = CountVisible();
            if (count == 0) return new Size(0, 0);

            double width = double.IsInfinity(availableSize.Width) ? MaxTileWidth * count : availableSize.Width;

            _columns = ChooseColumns(count, width);
            int rows = (count + _columns - 1) / _columns;
            _tileWidth = Math.Min(width / _columns, MaxTileWidth);

            // First pass: natural height of the tallest tile at this width.
            double tallest = 0;
            foreach (UIElement child in InternalChildren)
            {
                if (child.Visibility == Visibility.Collapsed) continue;
                child.Measure(new Size(_tileWidth, MaxTileHeight));
                tallest = Math.Max(tallest, child.DesiredSize.Height);
            }

            // Share available height between rows, capped; never shorter than the content needs.
            double share = double.IsInfinity(availableSize.Height)
                ? tallest
                : Math.Max(0, availableSize.Height - ReservedHeight) / rows;
            _rowHeight = Math.Max(tallest, Math.Min(share, MaxTileHeight));

            foreach (UIElement child in InternalChildren)
            {
                if (child.Visibility == Visibility.Collapsed) continue;
                child.Measure(new Size(_tileWidth, _rowHeight));
            }

            return new Size(_tileWidth * Math.Min(_columns, count), _rowHeight * rows);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            int index = 0;
            foreach (UIElement child in InternalChildren)
            {
                if (child.Visibility == Visibility.Collapsed) continue;

                int row = index / _columns;
                int col = index % _columns;
                child.Arrange(new Rect(col * _tileWidth, row * _rowHeight, _tileWidth, _rowHeight));
                index++;
            }

            return finalSize;
        }

        /// <summary>
        /// Largest column count that fits, nudged down to an even divisor of <paramref name="count"/>
        /// when one is close (within ~40% of what fits) so rows come out full.
        /// </summary>
        private int ChooseColumns(int count, double width)
        {
            int fit = Math.Max(1, (int)Math.Floor(width / Math.Max(1, MinTileWidth)));
            fit = Math.Min(fit, count);

            int floor = Math.Max(1, (int)Math.Ceiling(fit * 0.6));
            for (int c = fit; c >= floor; c--)
            {
                if (count % c == 0) return c;
            }

            return fit;
        }

        private int CountVisible()
        {
            int n = 0;
            foreach (UIElement child in InternalChildren)
            {
                if (child.Visibility != Visibility.Collapsed) n++;
            }
            return n;
        }
    }
}
