using DSAMVVM.Core.Interfaces.Infrastructure;
using DSAMVVM.MVVM.Model;
using DSAMVVM.MVVM.View.Helpers;
using DSAMVVM.MVVM.View.Resources;
using Microsoft.Extensions.DependencyInjection;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DSAMVVM.MVVM.ViewModel;

namespace DSAMVVM
{
    public partial class MainWindow
    {
        public MainWindow()
        {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;

            // handledEventsToo: the editable ComboBox handles Enter / item clicks itself while its dropdown is open.
            SearchBox.AddHandler(PreviewKeyDownEvent, new KeyEventHandler(SearchBox_KeyDown), handledEventsToo: true);
            SearchBox.AddHandler(PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(SearchBox_ItemMouseUp), handledEventsToo: true);
            SourceInitialized += (_, _) =>
            {
                // HWND exists but the window isn't visible yet: restore the saved placement, then chrome.
                WindowPlacementHelper.Restore(this, App.Settings?.Ui?.Window);
                ApplyWindowStateChrome();
            };
            SizeChanged += (_, _) => (DataContext as MainViewModel)?.UpdateWindowWidth(ActualWidth);
            Closing += (_, _) => CaptureWindowPlacement(requestSave: false); // App shutdown persists App.Settings
        }

        /// <summary>
        /// Writes current bounds into settings. Pass requestSave when hiding to tray, since no shutdown save follows.
        /// </summary>
        private void CaptureWindowPlacement(bool requestSave)
        {
            var settings = App.Settings;
            if (settings?.Ui is null) return;

            settings.Ui.Window ??= new MVVM.Model.Config.UI.WindowPlacementSettings();
            WindowPlacementHelper.Capture(this, settings.Ui.Window);

            if (requestSave)
            {
                App.Services.GetService<ISettingsService>()?.RequestSave(settings, Globals.g_SettingsPath);
            }
        }

        private void HideToTray()
        {
            CaptureWindowPlacement(requestSave: true);
            Hide();
        }

        /// <summary>
        /// Square corners and inset the shell when maximized (a frameless maximized window extends past the
        /// monitor work area by the resize border); restore rounded chrome otherwise.
        /// </summary>
        private void ApplyWindowStateChrome()
        {
            bool maximized = WindowState == WindowState.Maximized;

            if (maximized)
            {
                // Resize border + padded border (SM_CXPADDEDBORDER) ≈ how far a maximized frameless window overhangs.
                var b = SystemParameters.WindowResizeBorderThickness;
                double pad = SystemParameters.WindowNonClientFrameThickness.Left - b.Left;
                if (pad < 0 || double.IsNaN(pad)) pad = 0;
                RootBorder.Margin = new Thickness(b.Left + pad, b.Top + pad, b.Right + pad, b.Bottom + pad);
                RootBorder.CornerRadius = new CornerRadius(0);
                SidebarBorder.CornerRadius = (CornerRadius)FindResource("AppCorner.Sidebar.Maximized");
                MaximizeButton.Content = Glyphs.ChromeRestore;
                MaximizeButton.ToolTip = "Restore Down";
            }
            else
            {
                RootBorder.Margin = new Thickness(0);
                RootBorder.CornerRadius = (CornerRadius)FindResource("AppCorner.All");
                SidebarBorder.CornerRadius = (CornerRadius)FindResource("AppCorner.Sidebar");
                MaximizeButton.Content = Glyphs.ChromeMaximize;
                MaximizeButton.ToolTip = "Maximize";
            }

            WindowBackdropHelper.ApplyModernAttributes(
                this,
                corner: maximized ? WindowBackdropHelper.CornerPreference.DoNotRound : WindowBackdropHelper.CornerPreference.Round);
        }

        private void ToggleMaximize()
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

        // --- Responsive omnibar ---
        private const double SearchMinWidth = 180;
        private const double SearchMaxWidth = 480;
        private const double SearchWidthRatio = 0.4;  // of the content header column (~288px at default size)
        private const double SearchButtonGap = 24;    // minimum clearance before the window buttons

        private void HeaderLayout_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateSearchBoxWidth();

        /// <summary>
        /// Keeps the omnibar centered over the content column while capping its width so its right edge
        /// never comes closer than <see cref="SearchButtonGap"/> to the window buttons.
        /// </summary>
        private void UpdateSearchBoxWidth()
        {
            double columnWidth = HeaderContentGrid.ActualWidth;
            if (columnWidth <= 0) return;

            double buttonsLeft = columnWidth - WindowButtons.Margin.Right - WindowButtons.ActualWidth;
            double maxByGap = 2 * (buttonsLeft - SearchButtonGap - columnWidth / 2);
            double preferred = columnWidth * SearchWidthRatio;

            SearchBox.Width = Math.Clamp(Math.Min(preferred, maxByGap), SearchMinWidth, SearchMaxWidth);
        }

        // --- Maximize button right-click menu ---

        private void ResetWindowSize_Click(object sender, RoutedEventArgs e) => ResetToDefaultSize();

        /// <summary>
        /// Restores the default window size and persists it. Centered on the current monitor, or on the
        /// primary monitor when <paramref name="onPrimaryMonitor"/> is set (rescue paths).
        /// Shared by the Maximize button menu and the Settings view.
        /// </summary>
        public void ResetToDefaultSize(bool onPrimaryMonitor = false)
        {
            WindowPlacementHelper.ResetToDefault(this, onPrimaryMonitor);
            CaptureWindowPlacement(requestSave: true);
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.OldValue is MainViewModel oldVm)
            {
                oldVm.PropertyChanged -= OnViewModelPropertyChanged;
            }
            if (e.NewValue is MainViewModel newVm)
            {
                Title = newVm.WindowTitle;
                newVm.PropertyChanged += OnViewModelPropertyChanged;
            }
        }

        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.WindowTitle) && sender is MainViewModel vm)
            {
                Title = vm.WindowTitle;
            }
        }

        // Allow dragging the window from the title bar
        // Double-click toggles maximize; dragging from maximized restores under the cursor. DragMove gives native Aero Snap.
        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState != MouseButtonState.Pressed) return;

            if (e.ClickCount == 2)
            {
                ToggleMaximize();
                e.Handled = true;
                return;
            }

            if (WindowState == WindowState.Maximized)
            {
                // Keep the cursor at the same relative X across the title bar after restoring.
                var cursorInWindow = e.GetPosition(this);
                double ratioX = ActualWidth > 0 ? cursorInWindow.X / ActualWidth : 0.5;
                var cursorOnScreen = PointToScreen(cursorInWindow);
                var source = PresentationSource.FromVisual(this);
                if (source?.CompositionTarget is not null)
                {
                    cursorOnScreen = source.CompositionTarget.TransformFromDevice.Transform(cursorOnScreen);
                }

                double restoreWidth = RestoreBounds.Width > 0 ? RestoreBounds.Width : Width;
                WindowState = WindowState.Normal;
                Left = cursorOnScreen.X - restoreWidth * ratioX;
                Top = cursorOnScreen.Y - cursorInWindow.Y;
            }

            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
                // Mouse button released before DragMove started — ignore.
            }
        }

        // Minimize window
        private void Minimize_Click(object sender, RoutedEventArgs e)
        {
            if (App.Settings.Ui.Tray.EnableTrayIcon && App.Settings.Ui.Tray.MinimizeToTray)
            {
                HideToTray();
            }
            else
            {
                this.WindowState = WindowState.Minimized;
            }
        }

        // Close window
        private void Close_Click(object sender, RoutedEventArgs e)
        {
            if (App.Settings.Ui.Tray.EnableTrayIcon && App.Settings.Ui.Tray.CloseToTray)
            {
                HideToTray();
            }
            else
            {
                this.Close();
            }
        }

        // Opens the dropdown context menu on left-click of the warning icon
        private void FeedbackButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { ContextMenu: not null } btn) return;
            btn.ContextMenu.PlacementTarget = btn;
            btn.ContextMenu.IsOpen = true;
        }

        private bool IsSettingsSearchMode => DataContext is MainViewModel { IsSettingsSearchMode: true };

        // Show history dropdown when clicking in the search box
        private void SearchBox_ShowHistory(object sender, MouseButtonEventArgs e)
        {
            if (sender is not ComboBox combo) return;

            // Settings mode: re-open suggestions (or the "No matching settings" row) for the current text.
            // Directory mode: only open when there is history to show.
            if (IsSettingsSearchMode ? !string.IsNullOrWhiteSpace(combo.Text) : combo.Items.Count > 0)
            {
                combo.IsDropDownOpen = true;
            }
        }

        // Close the dropdown as soon as typing starts to avoid double-Enter issue
        private void SearchBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            // Settings mode keeps the dropdown open while typing; suggestions are driven from TextChanged.
            if (IsSettingsSearchMode) return;

            if (sender is ComboBox { IsDropDownOpen: true } combo)
            {
                combo.IsDropDownOpen = false;
            }
        }

        // Settings mode: open/close the suggestion dropdown as the user types.
        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!IsSettingsSearchMode || sender is not ComboBox combo) return;
            if (e.OriginalSource is not TextBox textBox || !textBox.IsKeyboardFocusWithin) return;

            bool hasText = !string.IsNullOrWhiteSpace(textBox.Text);
            if (hasText == combo.IsDropDownOpen) return;

            // Opening an editable ComboBox selects all its text; restore the caret so the next keystroke appends.
            int caret = textBox.CaretIndex;
            combo.IsDropDownOpen = hasText;
            if (hasText)
            {
                textBox.Select(caret, 0);
            }
        }

        // Settings mode: Enter jumps to the highlighted (or top) suggestion; Escape clears the box.
        // Registered with handledEventsToo because the ComboBox marks Enter handled while its dropdown is open.
        private void SearchBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (!IsSettingsSearchMode || sender is not ComboBox combo || DataContext is not MainViewModel vm) return;

            switch (e.Key)
            {
                case Key.Enter:
                    combo.IsDropDownOpen = false;
                    vm.NavigateToSettingCommand.Execute(vm.SelectedSearchItem);
                    e.Handled = true;
                    break;

                case Key.Escape when combo.IsDropDownOpen || !string.IsNullOrEmpty(combo.Text):
                    combo.IsDropDownOpen = false;
                    vm.SelectedSearchItem = null;
                    vm.SearchQuery = string.Empty;
                    e.Handled = true;
                    break;
            }
        }

        // Settings mode: clicking a suggestion jumps to it.
        // The ComboBox selects the item and then closes, so we act on the item under the mouse directly.
        private void SearchBox_ItemMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!IsSettingsSearchMode || DataContext is not MainViewModel vm) return;
            if (e.OriginalSource is not DependencyObject source) return;

            var item = ItemsControl.ContainerFromElement(SearchBox, source) as ComboBoxItem;
            if (item?.DataContext is not Core.Models.SettingsSearchEntry entry) return;

            SearchBox.IsDropDownOpen = false;
            vm.NavigateToSettingCommand.Execute(entry);
            e.Handled = true;
        }

        private WindowState _lastNonMinimizedState = WindowState.Normal;

        protected override void OnStateChanged(EventArgs e)
        {
            if (WindowState == WindowState.Minimized)
            {
                if (App.Settings.Ui.Tray.EnableTrayIcon && App.Settings.Ui.Tray.MinimizeToTray)
                {
                    // Return to the pre-minimize state (Normal or Maximized) so the tray restore matches.
                    bool wasMaximized = _lastNonMinimizedState == WindowState.Maximized;
                    WindowState = wasMaximized ? WindowState.Maximized : WindowState.Normal;
                    HideToTray();
                }
            }
            else
            {
                _lastNonMinimizedState = WindowState;
                ApplyWindowStateChrome();
            }

            base.OnStateChanged(e);
        }
    }
}
