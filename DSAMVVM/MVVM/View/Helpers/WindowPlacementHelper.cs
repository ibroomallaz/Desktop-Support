using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using DSAMVVM.MVVM.Model.Config.UI;

namespace DSAMVVM.MVVM.View.Helpers
{
    /// <summary>
    /// Saves and restores the main window placement through Win32 <c>GetWindowPlacement</c> /
    /// <c>SetWindowPlacement</c>, so Windows handles multi-monitor layouts and per-monitor scaling.
    /// <para>
    /// On restore the saved rectangle is first fitted inside the work area (screen minus taskbar) of the
    /// nearest connected monitor, so the window can never come back off-screen, under the taskbar, or in
    /// a gap between monitors.
    /// </para>
    /// </summary>
    public static partial class WindowPlacementHelper
    {
        /// <summary>Command-line flag that skips the saved placement and opens at the default size.</summary>
        public const string ResetWindowArg = "--reset-window";

        private const int SW_HIDE = 0;
        private const int SW_SHOWNORMAL = 1;
        private const int SW_SHOWMINIMIZED = 2;
        private const int SW_SHOWMAXIMIZED = 3;
        private const int WPF_RESTORETOMAXIMIZED = 0x0002;
        private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
        private const uint MONITOR_DEFAULTTOPRIMARY = 0x00000001;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
            public readonly int Width => Right - Left;
            public readonly int Height => Bottom - Top;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WINDOWPLACEMENT
        {
            public int length;
            public int flags;
            public int showCmd;
            public POINT ptMinPosition;
            public POINT ptMaxPosition;
            public RECT rcNormalPosition;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [LibraryImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);

        [LibraryImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool SetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);

        [LibraryImport("user32.dll")]
        private static partial IntPtr MonitorFromRect(ref RECT lprc, uint dwFlags);

        [LibraryImport("user32.dll")]
        private static partial IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        /// <summary>
        /// Applies the saved placement. Call from <c>SourceInitialized</c>: the HWND exists but the window
        /// has not been shown yet. Falls back to the XAML defaults (centered) when there's nothing usable.
        /// </summary>
        public static void Restore(Window window, WindowPlacementSettings? placement)
        {
            if (placement is null || !placement.RememberPlacement || App.HasArg(ResetWindowArg)) return;

            placement.Normalize();
            if (!placement.HasBounds) return;

            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            var wp = NewPlacement();
            if (!GetWindowPlacement(hwnd, ref wp)) return;

            var saved = new RECT
            {
                Left = placement.NormalLeft!.Value,
                Top = placement.NormalTop!.Value,
                Right = placement.NormalRight!.Value,
                Bottom = placement.NormalBottom!.Value,
            };

            wp.rcNormalPosition = FitToNearestWorkArea(saved);
            // SW_HIDE: don't show early; WPF's Show() makes it visible. WPF reads the new bounds back from the
            // HWND (WM_MOVE/WM_SIZE), so Left/Top/Width/Height stay in sync without setting them here.
            wp.showCmd = SW_HIDE;
            wp.flags = 0;

            window.WindowStartupLocation = WindowStartupLocation.Manual;
            SetWindowPlacement(hwnd, ref wp);

            // Maximized is applied through WPF so its state, Restore Down and maximized chrome all line up.
            if (placement.IsMaximized)
            {
                window.WindowState = WindowState.Maximized;
            }
        }

        /// <summary>
        /// Writes the window's restored rectangle and maximized state into <paramref name="placement"/>.
        /// Works whether the window is normal, maximized, minimized or hidden in the tray.
        /// </summary>
        public static void Capture(Window window, WindowPlacementSettings placement)
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            var wp = NewPlacement();
            if (!GetWindowPlacement(hwnd, ref wp)) return;

            var r = wp.rcNormalPosition;
            if (r.Width <= 0 || r.Height <= 0) return;

            placement.NormalLeft = r.Left;
            placement.NormalTop = r.Top;
            placement.NormalRight = r.Right;
            placement.NormalBottom = r.Bottom;
            placement.IsMaximized = wp.showCmd == SW_SHOWMAXIMIZED
                                    || (wp.showCmd == SW_SHOWMINIMIZED && (wp.flags & WPF_RESTORETOMAXIMIZED) != 0);
        }

        /// <summary>
        /// Brings the window back to the default size, centered on the work area of the monitor it's on
        /// (or the primary monitor if it's off every screen), then shows and activates it.
        /// </summary>
        public static void ResetToDefault(Window window)
        {
            var hwnd = new WindowInteropHelper(window).Handle;

            if (window.WindowState != WindowState.Normal)
            {
                window.WindowState = WindowState.Normal;
            }

            if (hwnd != IntPtr.Zero && TryGetWorkArea(hwnd, out var work, out double scale))
            {
                // Default size is in DIPs; convert to this monitor's pixels.
                int w = (int)Math.Round(WindowPlacementSettings.DefaultWidth * scale);
                int h = (int)Math.Round(WindowPlacementSettings.DefaultHeight * scale);
                w = Math.Min(w, work.Width);
                h = Math.Min(h, work.Height);

                var target = new RECT
                {
                    Left = work.Left + (work.Width - w) / 2,
                    Top = work.Top + (work.Height - h) / 2,
                };
                target.Right = target.Left + w;
                target.Bottom = target.Top + h;

                var wp = NewPlacement();
                if (GetWindowPlacement(hwnd, ref wp))
                {
                    wp.rcNormalPosition = ScreenToWorkspace(target);
                    wp.showCmd = SW_SHOWNORMAL;
                    wp.flags = 0;
                    SetWindowPlacement(hwnd, ref wp);
                }
            }
            else
            {
                // No HWND yet: rely on WPF defaults.
                window.Width = WindowPlacementSettings.DefaultWidth;
                window.Height = WindowPlacementSettings.DefaultHeight;
                window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }

            if (!window.IsVisible) window.Show();
            window.Activate();
        }

        // --- helpers ---

        private static WINDOWPLACEMENT NewPlacement() => new() { length = Marshal.SizeOf<WINDOWPLACEMENT>() };

        /// <summary>
        /// Shrinks <paramref name="workspaceRect"/> to fit and moves it fully inside the work area of the
        /// nearest monitor. Input and output are in workspace coordinates (as used by WINDOWPLACEMENT).
        /// </summary>
        private static RECT FitToNearestWorkArea(RECT workspaceRect)
        {
            var screenRect = WorkspaceToScreen(workspaceRect);

            var monitor = MonitorFromRect(ref screenRect, MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref mi)) return workspaceRect;

            var work = mi.rcWork;
            int w = Math.Min(screenRect.Width, work.Width);
            int h = Math.Min(screenRect.Height, work.Height);
            int left = Math.Clamp(screenRect.Left, work.Left, work.Right - w);
            int top = Math.Clamp(screenRect.Top, work.Top, work.Bottom - h);

            return ScreenToWorkspace(new RECT { Left = left, Top = top, Right = left + w, Bottom = top + h });
        }

        /// <summary>Work area (screen coords) and DPI scale of the monitor the window is on.</summary>
        private static bool TryGetWorkArea(IntPtr hwnd, out RECT work, out double scale)
        {
            work = default;
            scale = 1.0;

            var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTOPRIMARY);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref mi)) return false;

            work = mi.rcWork;
            scale = GetScale(hwnd);
            return true;
        }

        /// <summary>Pixels per DIP for the window's current monitor (1.0 at 100% scaling).</summary>
        private static double GetScale(IntPtr hwnd)
        {
            var source = HwndSource.FromHwnd(hwnd);
            double s = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
            return s > 0 ? s : 1.0;
        }

        /// <summary>
        /// WINDOWPLACEMENT rectangles are in workspace coordinates, which are offset from screen coordinates by
        /// the primary monitor's work-area origin (non-zero when the taskbar is docked top or left).
        /// </summary>
        private static POINT PrimaryWorkspaceOffset()
        {
            var pt = new RECT { Left = 0, Top = 0, Right = 1, Bottom = 1 };
            var primary = MonitorFromRect(ref pt, MONITOR_DEFAULTTOPRIMARY);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (primary == IntPtr.Zero || !GetMonitorInfo(primary, ref mi)) return default;
            return new POINT
            {
                X = mi.rcWork.Left - mi.rcMonitor.Left,
                Y = mi.rcWork.Top - mi.rcMonitor.Top,
            };
        }

        private static RECT WorkspaceToScreen(RECT r)
        {
            var o = PrimaryWorkspaceOffset();
            return new RECT { Left = r.Left + o.X, Top = r.Top + o.Y, Right = r.Right + o.X, Bottom = r.Bottom + o.Y };
        }

        private static RECT ScreenToWorkspace(RECT r)
        {
            var o = PrimaryWorkspaceOffset();
            return new RECT { Left = r.Left - o.X, Top = r.Top - o.Y, Right = r.Right - o.X, Bottom = r.Bottom - o.Y };
        }
    }
}
