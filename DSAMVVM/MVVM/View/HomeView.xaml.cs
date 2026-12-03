using System.Windows;
using System.Windows.Input;
using DSAMVVM.MVVM.ViewModel;

namespace DSAMVVM.MVVM.View
{
    public partial class HomeView
    {
        public HomeView()
        {
            InitializeComponent();

            // Rotate tips only while Home is actually on screen (navigated to, window not hidden/minimized).
            IsVisibleChanged += (_, e) => Vm?.SetHomeVisible((bool)e.NewValue);
            Unloaded += (_, _) => Vm?.SetHomeVisible(false);
        }

        private HomeViewModel? Vm => DataContext as HomeViewModel;

        // Pause auto-rotation while the pointer is over the tip so it can be read.
        private void TipCard_MouseEnter(object sender, MouseEventArgs e)
        {
            if (Vm is { } vm) vm.IsTipHovered = true;
        }

        private void TipCard_MouseLeave(object sender, MouseEventArgs e)
        {
            if (Vm is { } vm) vm.IsTipHovered = false;
        }
    }
}
