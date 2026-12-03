using System.Windows;
using System.Windows.Controls;

namespace DSAMVVM.MVVM.View.Helpers
{
    /// <summary>
    /// Shows its child only when the space it is given is at least <see cref="MinFitHeight"/>;
    /// otherwise it renders nothing and takes no room. Lets optional content (e.g. Home tips) appear
    /// in leftover height after a window resize without crowding the default layout.
    /// <para><see cref="IsRoomy"/> becomes true at <see cref="RoomyHeight"/>, letting the child switch to a fuller layout.</para>
    /// </summary>
    public sealed class FitOrHideHost : Decorator
    {
        public static readonly DependencyProperty MinFitHeightProperty = DependencyProperty.Register(
            nameof(MinFitHeight), typeof(double), typeof(FitOrHideHost),
            new FrameworkPropertyMetadata(48.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

        public static readonly DependencyProperty RoomyHeightProperty = DependencyProperty.Register(
            nameof(RoomyHeight), typeof(double), typeof(FitOrHideHost),
            new FrameworkPropertyMetadata(96.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

        private static readonly DependencyPropertyKey IsRoomyPropertyKey = DependencyProperty.RegisterReadOnly(
            nameof(IsRoomy), typeof(bool), typeof(FitOrHideHost), new PropertyMetadata(false));

        public static readonly DependencyProperty IsRoomyProperty = IsRoomyPropertyKey.DependencyProperty;

        /// <summary>Below this available height the child is hidden.</summary>
        public double MinFitHeight
        {
            get => (double)GetValue(MinFitHeightProperty);
            set => SetValue(MinFitHeightProperty, value);
        }

        /// <summary>At or above this available height <see cref="IsRoomy"/> is true.</summary>
        public double RoomyHeight
        {
            get => (double)GetValue(RoomyHeightProperty);
            set => SetValue(RoomyHeightProperty, value);
        }

        public bool IsRoomy => (bool)GetValue(IsRoomyProperty);

        private bool _fits;

        protected override Size MeasureOverride(Size constraint)
        {
            if (Child is null) return new Size(0, 0);

            double h = constraint.Height;
            _fits = double.IsInfinity(h) || h >= MinFitHeight;

            bool roomy = double.IsInfinity(h) || h >= RoomyHeight;
            if (IsRoomy != roomy)
            {
                // Updating within measure is safe here: it only changes the child's template state,
                // and the child is measured after this.
                SetValue(IsRoomyPropertyKey, roomy);
            }

            if (!_fits)
            {
                Child.Measure(new Size(0, 0));
                return new Size(0, 0);
            }

            Child.Measure(constraint);
            return Child.DesiredSize;
        }

        protected override Size ArrangeOverride(Size arrangeSize)
        {
            if (Child is null) return arrangeSize;

            if (!_fits)
            {
                Child.Arrange(new Rect(0, 0, 0, 0));
                Child.Opacity = 0;
                Child.IsHitTestVisible = false;
                return new Size(0, 0);
            }

            Child.Opacity = 1;
            Child.IsHitTestVisible = true;
            Child.Arrange(new Rect(arrangeSize));
            return arrangeSize;
        }
    }
}
