namespace DSAMVVM.MVVM.Model.Config.UI
{
    /// <summary>Rotating "Did you know?" tips card on the Home view.</summary>
    public sealed class HomeTipsSettings
    {
        public const int MinIntervalSeconds = 5;
        public const int MaxIntervalSeconds = 120;

        public bool Enabled { get; set; } = true;

        /// <summary>Seconds between automatic tip changes.</summary>
        public int RotationSeconds { get; set; } = 12;

        public void Normalize()
        {
            RotationSeconds = Math.Clamp(RotationSeconds, MinIntervalSeconds, MaxIntervalSeconds);
        }
    }
}
