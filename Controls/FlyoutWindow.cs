using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using NetworkTray7.Interop;
using Forms = System.Windows.Forms;

namespace NetworkTray7.Controls
{
    /// <summary>
    /// Base for Windows 7 style tray flyouts: a captionless window that keeps the
    /// system (Aero glass) sizing frame as its border but cannot be resized, does
    /// not show in the taskbar or Alt+Tab, hides when it loses focus or on Esc,
    /// and positions itself next to the notification area.
    /// </summary>
    public class FlyoutWindow : Window
    {
        /// <summary>
        /// Gap between the flyout's outer window bounds and the taskbar / screen edge,
        /// in DIPs (scaled with the DPI).
        /// </summary>
        private const double EdgeGap = 6;

        private Point _anchor;   // screen pixels
        private DateTime _hiddenAtUtc = DateTime.MinValue;
        private bool _destroying;

        public FlyoutWindow()
        {
            // WindowStyle=None drops the caption; CanResize keeps WS_THICKFRAME,
            // which DWM draws as the glass border Win7 flyouts have.
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.CanResize;
            ShowInTaskbar = false;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Background = Brushes.White;

            // SizeChanged comes before the HWND is resized: place it for the new size.
            SizeChanged += (s, e) => { if (IsVisible) Reposition(e.NewSize); };
        }

        /// <summary>
        /// True if the flyout was hidden (e.g. by deactivation) within the last few
        /// hundred ms. A tray click that deactivated the flyout should not reopen it.
        /// </summary>
        public bool WasJustHidden
        {
            get { return (DateTime.UtcNow - _hiddenAtUtc).TotalMilliseconds < 300; }
        }

        /// <summary>Shows the flyout next to the tray, anchored at the given screen point (pixels).</summary>
        public void ShowAt(System.Drawing.Point anchorPixels)
        {
            _anchor = new Point(anchorPixels.X, anchorPixels.Y);
            new WindowInteropHelper(this).EnsureHandle();
            Reposition();
            Show();
            // The first layout (and so the real size) may come only with Show.
            Reposition();
            Activate();
        }

        /// <summary>Shows the flyout anchored at the current cursor position (i.e. the clicked tray icon).</summary>
        public void ShowNearTray()
        {
            ShowAt(Forms.Cursor.Position);
        }

        /// <summary>
        /// Shows the flyout anchored at the notification area of the primary taskbar,
        /// for when it is opened without a tray click (e.g. by launching the app again).
        /// Falls back to the bottom-right corner of the primary screen.
        /// </summary>
        public void ShowNearNotificationArea()
        {
            var anchor = new System.Drawing.Point(
                Forms.Screen.PrimaryScreen.Bounds.Right - 1, Forms.Screen.PrimaryScreen.Bounds.Bottom - 1);

            IntPtr taskbar = NativeMethods.FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null);
            IntPtr tray = taskbar != IntPtr.Zero
                ? NativeMethods.FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null)
                : IntPtr.Zero;
            NativeMethods.RECT r;
            if (tray != IntPtr.Zero && NativeMethods.GetWindowRect(tray, out r))
                anchor = new System.Drawing.Point((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);

            ShowAt(anchor);
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var hwnd = new WindowInteropHelper(this).Handle;

            int style = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_STYLE);
            style &= ~(NativeMethods.WS_MAXIMIZEBOX | NativeMethods.WS_MINIMIZEBOX);
            NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_STYLE, style);

            int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
            NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, exStyle | NativeMethods.WS_EX_TOOLWINDOW);

            HwndSource.FromHwnd(hwnd).AddHook(WndProc);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_NCHITTEST)
            {
                // Keep the sizing frame visually, but report it as a plain border
                // so the cursor never turns into a resize arrow.
                int hit = NativeMethods.DefWindowProc(hwnd, msg, wParam, lParam).ToInt32();
                if (hit >= NativeMethods.HTLEFT && hit <= NativeMethods.HTBOTTOMRIGHT)
                {
                    handled = true;
                    return new IntPtr(NativeMethods.HTBORDER);
                }
            }
            return IntPtr.Zero;
        }

        protected override void OnDeactivated(EventArgs e)
        {
            base.OnDeactivated(e);
            HideFlyout();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                HideFlyout();
            }
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            // Alt+F4 and friends just hide; the tray icon owns the lifetime.
            base.OnClosing(e);
            if (!e.Cancel && !_destroying)
            {
                e.Cancel = true;
                HideFlyout();
            }
        }

        /// <summary>Really closes the window (Close() alone only hides it).</summary>
        public void Destroy()
        {
            _destroying = true;
            Close();
        }

        public void HideFlyout()
        {
            if (!IsVisible) return;
            _hiddenAtUtc = DateTime.UtcNow;
            Hide();
        }

        /// <summary>
        /// Places the window against the taskbar edge of the screen containing the
        /// anchor, centred on the anchor along the taskbar and clamped to the work area,
        /// <see cref="EdgeGap"/> away from both. Works in DIPs with WPF's outer window
        /// bounds. <paramref name="newSize"/> is the size the window is about to take
        /// (SizeChanged), when ActualWidth / ActualHeight may still be the old one.
        /// </summary>
        private void Reposition(Size? newSize = null)
        {
            double w = newSize.HasValue ? newSize.Value.Width : (ActualWidth > 0 ? ActualWidth : Width);
            double h = newSize.HasValue ? newSize.Value.Height : (ActualHeight > 0 ? ActualHeight : Height);
            if (double.IsNaN(w) || double.IsNaN(h)) return;

            var screen = Forms.Screen.FromPoint(new System.Drawing.Point((int)_anchor.X, (int)_anchor.Y));
            Rect b = ScreenPlacement.ToDips(this, screen.Bounds);
            Rect wa = ScreenPlacement.WorkArea(this, screen);
            Point anchor = ScreenPlacement.ToDips(this, _anchor);

            double x, y;
            if (wa.Top > b.Top)              // taskbar at top
            {
                y = wa.Top + EdgeGap;
                x = anchor.X - w / 2;
            }
            else if (wa.Left > b.Left)       // taskbar at left
            {
                x = wa.Left + EdgeGap;
                y = anchor.Y - h / 2;
            }
            else if (wa.Right < b.Right)     // taskbar at right
            {
                x = wa.Right - w - EdgeGap;
                y = anchor.Y - h / 2;
            }
            else                             // bottom (default, also auto-hide)
            {
                y = wa.Bottom - h - EdgeGap;
                x = anchor.X - w / 2;
            }

            Left = Math.Max(wa.Left + EdgeGap, Math.Min(x, wa.Right - w - EdgeGap));
            Top = Math.Max(wa.Top + EdgeGap, Math.Min(y, wa.Bottom - h - EdgeGap));
        }
    }
}
