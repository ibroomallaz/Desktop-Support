using DSAMVVM.Core.Enums;
using DSAMVVM.Core.Logging;
using DSAMVVM.MVVM.View.Helpers;
using DSAMVVM.MVVM.ViewModel;
using DSAMVVM.MVVM.ViewModel.Overlays;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Navigation;


namespace DSAMVVM.MVVM.View.Overlays
{
    public partial class QuickSearchOverlayView
    {
        private const string LogTag = "QuickSearchOverlay";

        private readonly QuickSearchOverlayViewModel _viewModel;
        private bool _isClosing;

        public QuickSearchOverlayView(string capturedText, QuickSearchOverlayViewModel viewModel)
        {
            InitializeComponent();
            SourceInitialized += (_, _) => WindowBackdropHelper.ApplyModernAttributes(this);

            _viewModel = viewModel;
            DataContext = _viewModel;

            // Capture all hyperlink clicks in this independent window
            AddHandler(Hyperlink.RequestNavigateEvent, new RequestNavigateEventHandler(OnHyperlinkClicked));

            // Wire up window actions from the ViewModel
            _viewModel.CloseAction = () =>
            {
                if (!_isClosing) Close();
            };

            _viewModel.ReactivateAction = () =>
            {
                if (_isClosing) return;
                Topmost = true;
                Activate();
                SearchBox.Focus();
            };

            // Let the ViewModel sanitize and load the text
            _viewModel.LoadCapturedText(capturedText);

            Loaded += (_, _) =>
            {
                SearchBox.Focus();
                SearchBox.CaretIndex = SearchBox.Text.Length;
            };

            // Safeguard for window closing
            Closing += (_, _) => _isClosing = true;

            Deactivated += (_, _) =>
            {
                _viewModel.IsAltHeld = false;
                if (!_isClosing && !_viewModel.SuppressDeactivateClose)
                {
                    Close();
                }
            };
        }

        // ---  LINK ROUTING ---
        private async void OnHyperlinkClicked(object sender, RequestNavigateEventArgs e)
        {
            e.Handled = true; // Prevent default WPF behavior

            string url = e.Uri.OriginalString;

            // 1. Send the URL to the router
            await RunSafeAsync(() => _viewModel.RouteLinkClickAsync(url));

            // 2. Wait 50ms for the Main Window to steal focus, then close ourselves
            await Task.Delay(50);
            if (!_isClosing) Close();
        }

        // Enables window dragging
        private void DragBorder_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                DragMove();
            }
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        // --- KEYBOARD SHORTCUT ROUTING ---
        protected override async void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);

            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
                return;
            }

            // Track Alt hold so Row 2 morphs into Entra targets & Alt keycaps
            if (e.Key == Key.System && (e.SystemKey == Key.LeftAlt || e.SystemKey == Key.RightAlt))
            {
                _viewModel.IsAltHeld = true;
                return;
            }

            var modifiers = Keyboard.Modifiers;

            if (e.Key == Key.E && modifiers == ModifierKeys.Control)
            {
                _viewModel.ToggleSourceCommand.Execute(null);
                e.Handled = true;
                return;
            }

            bool isEnter = e.Key == Key.Enter || (e.Key == Key.System && e.SystemKey == Key.Enter);
            if (!isEnter) return;

            // Flow B: Alt + Enter => Entra User, Alt + Shift + Enter => Entra Device
            if (modifiers == (ModifierKeys.Alt | ModifierKeys.Shift))
            {
                e.Handled = true;
                await TriggerEntraSearchAsync(EntraViewModel.EntraSearchMode.Device);
                return;
            }

            if (modifiers == ModifierKeys.Alt)
            {
                e.Handled = true;
                await TriggerEntraSearchAsync(EntraViewModel.EntraSearchMode.User);
                return;
            }

            if (_viewModel.IsEntraSelected)
            {
                EntraViewModel.EntraSearchMode? entraMode = modifiers switch
                {
                    ModifierKeys.Shift => EntraViewModel.EntraSearchMode.Device,
                    ModifierKeys.None  => EntraViewModel.EntraSearchMode.User,
                    _                  => null
                };

                if (entraMode is { } mode)
                {
                    e.Handled = true;
                    await TriggerEntraSearchAsync(mode);
                    return;
                }
            }

            AppView? targetView = modifiers switch
            {
                ModifierKeys.Shift   => AppView.Computer,
                ModifierKeys.Control => AppView.Group,
                ModifierKeys.None    => AppView.User,
                _                    => null
            };

            if (targetView is not { } view) return;
            e.Handled = true;
            await TriggerSearchAsync(view);
        }

        protected override void OnPreviewKeyUp(KeyEventArgs e)
        {
            base.OnPreviewKeyUp(e);

            if (e.Key == Key.System && (e.SystemKey == Key.LeftAlt || e.SystemKey == Key.RightAlt))
            {
                _viewModel.IsAltHeld = false;
                e.Handled = true;
                return;
            }

            if ((Keyboard.Modifiers & ModifierKeys.Alt) == 0 && _viewModel.IsAltHeld)
            {
                _viewModel.IsAltHeld = false;
            }
        }

        // --- BUTTON CLICK ROUTING ---
        private async void BtnUser_Click(object sender, RoutedEventArgs e) => await TriggerSearchAsync(AppView.User);
        private async void BtnComputer_Click(object sender, RoutedEventArgs e) => await TriggerSearchAsync(AppView.Computer);
        private async void BtnGroup_Click(object sender, RoutedEventArgs e) => await TriggerSearchAsync(AppView.Group);
        private async void BtnEntraUser_Click(object sender, RoutedEventArgs e) => await TriggerEntraSearchAsync(EntraViewModel.EntraSearchMode.User);
        private async void BtnEntraDevice_Click(object sender, RoutedEventArgs e) => await TriggerEntraSearchAsync(EntraViewModel.EntraSearchMode.Device);

        private Task TriggerSearchAsync(AppView view)
        {
            var anchor = view == AppView.Group ? BtnGroupTarget : null;
            return RunSafeAsync(() => _viewModel.ExecuteInlineSearchAsync(view, anchor));
        }

        private Task TriggerEntraSearchAsync(EntraViewModel.EntraSearchMode mode)
        {
            return RunSafeAsync(() => _viewModel.ExecuteInlineSearchAsync(AppView.Entra, null, mode));
        }

        // Called from async void handlers: exceptions must not escape or they crash the process.
        private static async Task RunSafeAsync(Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                Log.Error(LogTag, $"Quick search action failed: {ex.Message}", ex);
            }
        }
    }
}
