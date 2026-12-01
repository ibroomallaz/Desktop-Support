using DSAMVVM.Core.Logging;
using DSAMVVM.Core.Services.Search;
using DSAMVVM.MVVM.ViewModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace DSAMVVM.MVVM.View
{
    public partial class SettingsView
    {
        private SettingsViewModel? _subscribedVm;

        public SettingsView()
        {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            UnsubscribeVm();
            if (e.NewValue is SettingsViewModel vm)
            {
                SubscribeVm(vm);
            }
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            ValidateSearchAnchors();

            if (DataContext is not SettingsViewModel vm) return;
            if (_subscribedVm != vm)
            {
                UnsubscribeVm();
                SubscribeVm(vm);
            }

            if (string.IsNullOrWhiteSpace(vm.PendingAnchor)) return;
            var anchor = vm.PendingAnchor;
            vm.PendingAnchor = null;
            ScrollToAnchor(anchor);
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            UnsubscribeVm();
        }

        private void SubscribeVm(SettingsViewModel vm)
        {
            _subscribedVm = vm;
            _subscribedVm.ScrollToAnchorRequested += OnScrollToAnchorRequested;
        }

        private void UnsubscribeVm()
        {
            if (_subscribedVm == null) return;
            _subscribedVm.ScrollToAnchorRequested -= OnScrollToAnchorRequested;
            _subscribedVm = null;
        }

        private void OnScrollToAnchorRequested(string anchor)
        {
            ScrollToAnchor(anchor);
        }

        private void ScrollToAnchor(string anchor)
        {
            if (string.IsNullOrWhiteSpace(anchor)) return;

            Dispatcher.InvokeAsync(() =>
            {
                if (FindName(anchor) is not FrameworkElement element) return;
                element.BringIntoView();
                FlashElement(element);
            }, DispatcherPriority.Loaded);
        }

        private static bool _anchorsValidated;

        /// <summary>
        /// Debug builds only: warns once if a settings search entry points at a card x:Name that doesn't exist,
        /// e.g. after a card is renamed or removed without updating <see cref="SettingsSearchCatalog"/>.
        /// </summary>
        [Conditional("DEBUG")]
        private void ValidateSearchAnchors()
        {
            if (_anchorsValidated) return;
            _anchorsValidated = true;

            var missing = SettingsSearchCatalog.Entries
                .Select(entry => entry.Anchor)
                .Distinct()
                .Where(anchor => FindName(anchor) is not FrameworkElement)
                .ToList();

            if (missing.Count == 0) return;

            var message = $"Settings search anchors not found in SettingsView.xaml: {string.Join(", ", missing)}";
            Log.Warn("SettingsSearch", message);
            // Not Debug.Fail: on .NET without a debugger attached that terminates the process.
            Debug.WriteLine(message);
        }

        private static void FlashElement(FrameworkElement element)
        {
            var anim = new DoubleAnimation
            {
                From = 0.35,
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(700),
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            element.BeginAnimation(OpacityProperty, anim);
        }
    }
}
