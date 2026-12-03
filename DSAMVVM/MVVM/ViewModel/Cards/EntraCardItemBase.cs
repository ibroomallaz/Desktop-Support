using System.Globalization;
using System.Windows.Input;
using DSAMVVM.Core.Utilities;

namespace DSAMVVM.MVVM.ViewModel.Cards
{
    /// <summary>
    /// Base view model for expandable history cards displayed in the Entra feed (devices and users).
    /// </summary>
    public abstract class EntraCardItemBase : ObservableObject
    {
        /// <summary>
        /// Raised when the user requests removing this card from the history feed.
        /// </summary>
        public event Action<EntraCardItemBase>? RemoveRequested;

        public string Query { get; }
        public DateTime Timestamp { get; protected set; }
        public string TimeFormatted => Timestamp.ToString("h:mm tt", CultureInfo.InvariantCulture);

        public string RelativeAgeText
        {
            get
            {
                var diff = DateTime.Now - Timestamp;
                if (diff.TotalMinutes < 1) return "just now";
                return diff.TotalMinutes < 60 ? $"{(int)diff.TotalMinutes} min ago" : $"{(int)diff.TotalHours}h ago";
            }
        }

        public bool IsStale => (DateTime.Now - Timestamp).TotalMinutes >= 5;

        private bool _isExpanded = true;
        public bool IsExpanded
        {
            get => _isExpanded;
            set
            {
                if (_isExpanded == value) return;
                _isExpanded = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsStale));
                OnPropertyChanged(nameof(RelativeAgeText));
            }
        }

        public ICommand ToggleExpandCommand { get; }
        public ICommand RemoveCommand { get; }

        /// <summary>
        /// Initializes common timestamp, expand/collapse, and remove card state.
        /// </summary>
        protected EntraCardItemBase(string query)
        {
            Query = query;
            Timestamp = DateTime.Now;
            ToggleExpandCommand = new RelayCommand(_ => IsExpanded = !IsExpanded);
            RemoveCommand = new RelayCommand(_ => RemoveRequested?.Invoke(this));
        }

        /// <summary>
        /// Refreshes the card's lookup timestamp and updates relative-age bindings.
        /// </summary>
        protected void TouchTimestamp()
        {
            Timestamp = DateTime.Now;
            OnPropertyChanged(nameof(TimeFormatted));
            OnPropertyChanged(nameof(RelativeAgeText));
            OnPropertyChanged(nameof(IsStale));
        }

        /// <summary>
        /// Formats an optional UTC timestamp into local time with a relative age suffix.
        /// </summary>
        protected static string FormatTimestamp(DateTimeOffset? value)
        {
            if (!value.HasValue) return "Never / Unknown";
            var local = value.Value.ToLocalTime();
            var age = DateTimeOffset.Now - local;
            string relative = age.TotalMinutes < 1
                ? "just now"
                : age.TotalHours < 1
                    ? $"{(int)age.TotalMinutes}m ago"
                    : age.TotalDays < 1
                        ? $"{(int)age.TotalHours}h ago"
                        : $"{(int)age.TotalDays}d ago";
            return $"{local:MMM dd, yyyy h:mm tt} ({relative})";
        }
    }
}
