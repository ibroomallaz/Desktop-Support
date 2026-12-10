using DSAMVVM.Core.Enums;
using DSAMVVM.Core.Logging;
using DSAMVVM.MVVM.View.Helpers;
using DSAMVVM.MVVM.ViewModel;
using DSAMVVM.MVVM.ViewModel.Overlays;
using System.ComponentModel;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Navigation;
using System.Windows.Threading;


namespace DSAMVVM.MVVM.View.Overlays
{
    public partial class QuickSearchOverlayView
    {
        private const string LogTag = "QuickSearchOverlay";

        private readonly QuickSearchOverlayViewModel _viewModel;

        // The overlay is built once and reused: "closing" it only hides it (see Dismiss / OnClosing).
        private bool _isDismissing = true;
        private bool _isBuilt;
        private bool _isOpening;
        private int _openCount; // lets delayed work tell whether the overlay was reopened since it started
        private bool _isPrewarming;
        private bool _allowClose;

        // Set once the window is destroyed (app exit). Delayed work (hyperlink delay, prewarm hide, DPI
        // re-center, sign-in reactivation) checks it: Hide/Activate/EnsureHandle throw on a closed window,
        // and an exception in a Dispatcher.BeginInvoke callback reaches DispatcherUnhandledException,
        // which App doesn't mark handled, so it would crash the app.
        public bool IsClosed { get; private set; }

        public QuickSearchOverlayView(QuickSearchOverlayViewModel viewModel)
        {
            InitializeComponent();
            SourceInitialized += (_, _) => WindowBackdropHelper.ApplyModernAttributes(this);

            _viewModel = viewModel;
            DataContext = _viewModel;

            // Capture all hyperlink clicks in this independent window
            AddHandler(Hyperlink.RequestNavigateEvent, new RequestNavigateEventHandler(OnHyperlinkClicked));

            // Wire up window actions from the ViewModel
            _viewModel.CloseAction = Dismiss;

            _viewModel.ReactivateAction = () =>
            {
                if (_isDismissing || IsClosed) return;
                Topmost = true;
                Activate();
                SearchBox.Focus();
            };

            Deactivated += (_, _) =>
            {
                _viewModel.IsAltHeld = false;
                if (!_viewModel.SuppressDeactivateClose)
                {
                    Dismiss();
                }
            };

            // Opening on a monitor with different scaling resizes the window after it's placed; re-center
            // once the new size has been laid out. Only while opening, so dragging the window to another
            // monitor doesn't snap it back.
            DpiChanged += (_, _) =>
            {
                if (!_isOpening) return;
                Dispatcher.BeginInvoke(() =>
                {
                    if (!_isDismissing && !IsClosed) WindowPlacementHelper.CenterOnCursorMonitor(this);
                }, DispatcherPriority.Loaded);
            };
        }

        /// <summary>
        /// Builds the HWND, applies templates and runs the first layout/render while invisible, so the first
        /// real open is as fast as every later one. Shown off-screen and unactivated, so it never takes focus.
        /// </summary>
        public void Prewarm()
        {
            if (_isBuilt || IsClosed) return;

            _isPrewarming = true;
            ShowOffscreen();

            // Render runs at a higher priority than ApplicationIdle, so the first frame is done before we hide.
            Dispatcher.BeginInvoke(() =>
            {
                if (!_isPrewarming || IsClosed) return; // ShowFor took over, or the app is exiting
                _isPrewarming = false;
                Hide();
            }, DispatcherPriority.ApplicationIdle);
        }

        /// <summary>First show, off-screen and unactivated: creates the HWND and sizes the window to content.</summary>
        private void ShowOffscreen()
        {
            _isBuilt = true;
            ShowActivated = false;
            Left = -32000;
            Top = -32000;
            Show();
        }

        /// <summary>
        /// Starts a fresh Quick Search session: resets state, centers on the monitor under the mouse and shows.
        /// </summary>
        public void ShowFor(string capturedText)
        {
            if (IsClosed) return; // App recreates the overlay if this ever happens

            // Never prewarmed (Quick Search enabled after startup): build it off-screen first so the
            // real size is known before centering. If a prewarm is still in flight, just take it over.
            if (!_isBuilt) ShowOffscreen();
            _isPrewarming = false;

            _openCount++;
            _viewModel.ResetForNewSession(capturedText);
            _isDismissing = false;
            ShowActivated = true;

            _isOpening = true;
            Dispatcher.BeginInvoke(() => _isOpening = false, DispatcherPriority.ContextIdle);

            // Size to the compact (no result) layout, then center. Centering twice covers a move to a monitor
            // with different scaling: the first move triggers the DPI resize, the second uses the final size.
            UpdateLayout();
            WindowPlacementHelper.CenterOnCursorMonitor(this);
            UpdateLayout();
            WindowPlacementHelper.CenterOnCursorMonitor(this);

            Show();
            Topmost = true;
            Activate();
            SearchBox.Focus();
            SearchBox.CaretIndex = SearchBox.Text.Length;
        }

        /// <summary>Hides the overlay and abandons any in-flight work, keeping the window for the next open.</summary>
        private void Dismiss()
        {
            if (_isDismissing || IsClosed) return;
            _isDismissing = true;

            // Clear before hiding so a stale result never flashes on the next show
            _viewModel.ResetForNewSession(null);
            Hide();
        }

        /// <summary>Destroys the cached window. Used when the app exits (a hidden window would keep it alive).</summary>
        public void ForceClose()
        {
            if (IsClosed) return; // e.g. Application.Shutdown() already closed it
            _allowClose = true;
            Close();
        }

        protected override void OnClosed(EventArgs e)
        {
            IsClosed = true;

            // Abandon in-flight searches and stop pending ViewModel work from calling back into this window
            _viewModel.ResetForNewSession(null);
            _viewModel.CloseAction = null;
            _viewModel.ReactivateAction = null;

            base.OnClosed(e);
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            // Alt+F4 or a stray Close() must not destroy the cached window.
            // Application.Shutdown() closes windows with cancellation ignored, so app exit is unaffected.
            if (!_allowClose)
            {
                e.Cancel = true;
                Dismiss();
            }

            base.OnClosing(e);
        }

        // ---  LINK ROUTING ---
        private void OnHyperlinkClicked(object sender, RequestNavigateEventArgs e)
        {
            e.Handled = true; // Prevent default WPF behavior

            string url = e.Uri.OriginalString;
            int openCount = _openCount;

            _ = RunSafeAsync(async () =>
            {
                try
                {
                    await _viewModel.RouteLinkClickAsync(url);
                }
                finally
                {
                    // Wait 50ms for the main window to take focus, then dismiss ourselves (even if routing
                    // failed; RunSafeAsync logs it) - unless the overlay was reopened meanwhile, because that
                    // newer open isn't ours to close.
                    await Task.Delay(50);
                    if (openCount == _openCount) Dismiss();
                }
            });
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
            Dismiss();
        }

        // --- KEYBOARD SHORTCUT ROUTING ---
        // Searches are started and not awaited: nothing runs after them, RunSafeAsync never throws, and
        // e.Handled must be set synchronously anyway (after an await the event has already finished routing).
        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);

            if (e.Key == Key.Escape)
            {
                Dismiss();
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
                // Holding Ctrl+E would otherwise flip AD/Entra on every auto-repeat
                if (!e.IsRepeat) _viewModel.ToggleSourceCommand.Execute(null);
                e.Handled = true;
                return;
            }

            bool isEnter = e.Key == Key.Enter || e is { Key: Key.System, SystemKey: Key.Enter };
            if (!isEnter) return;

            // Holding Enter auto-repeats ~30x/s; each repeat would start another directory query
            if (e.IsRepeat)
            {
                e.Handled = true;
                return;
            }

            // Flow B: Alt + Enter => Entra User, Alt + Shift + Enter => Entra Device
            if (modifiers == (ModifierKeys.Alt | ModifierKeys.Shift))
            {
                e.Handled = true;
                _ = TriggerEntraSearchAsync(EntraViewModel.EntraSearchMode.Device);
                return;
            }

            if (modifiers == ModifierKeys.Alt)
            {
                e.Handled = true;
                _ = TriggerEntraSearchAsync(EntraViewModel.EntraSearchMode.User);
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
                    _ = TriggerEntraSearchAsync(mode);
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
            _ = TriggerSearchAsync(view);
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
        private void BtnUser_Click(object sender, RoutedEventArgs e) => _ = TriggerSearchAsync(AppView.User);
        private void BtnComputer_Click(object sender, RoutedEventArgs e) => _ = TriggerSearchAsync(AppView.Computer);
        private void BtnGroup_Click(object sender, RoutedEventArgs e) => _ = TriggerSearchAsync(AppView.Group);
        private void BtnEntraUser_Click(object sender, RoutedEventArgs e) => _ = TriggerEntraSearchAsync(EntraViewModel.EntraSearchMode.User);
        private void BtnEntraDevice_Click(object sender, RoutedEventArgs e) => _ = TriggerEntraSearchAsync(EntraViewModel.EntraSearchMode.Device);

        private Task TriggerSearchAsync(AppView view)
        {
            var anchor = view == AppView.Group ? BtnGroupTarget : null;
            return RunSafeAsync(() => _viewModel.ExecuteInlineSearchAsync(view, anchor));
        }

        private Task TriggerEntraSearchAsync(EntraViewModel.EntraSearchMode mode)
        {
            return RunSafeAsync(() => _viewModel.ExecuteInlineSearchAsync(AppView.Entra, null, mode));
        }

        // Never faults: callers start these tasks and don't await them, so an escaping exception would
        // otherwise be lost silently.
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
