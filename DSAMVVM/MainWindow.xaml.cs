using DSAMVVM.MVVM.View.Helpers;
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
            SourceInitialized += (_, _) => WindowBackdropHelper.ApplyModernAttributes(this);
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
        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
                this.DragMove();
        }

        // Minimize window
        private void Minimize_Click(object sender, RoutedEventArgs e)
        {
            if (App.Settings.Ui.Tray.EnableTrayIcon && App.Settings.Ui.Tray.MinimizeToTray)
            {
                this.Hide();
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
                this.Hide();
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

        protected override void OnStateChanged(EventArgs e)
        {
            if (WindowState == WindowState.Minimized)
            {
                if (App.Settings.Ui.Tray.EnableTrayIcon && App.Settings.Ui.Tray.MinimizeToTray)
                {
                    WindowState = WindowState.Normal;
                    this.Hide();
                }
            }

            base.OnStateChanged(e);
        }
    }
}
