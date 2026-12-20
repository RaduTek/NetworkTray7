using System.Windows;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace NetworkTray7.Controls
{
    /// <summary>
    /// Converts screen coordinates (device pixels, as WinForms' Screen and Cursor give
    /// them) to a window's DIPs, for placing it with Left / Top. The window's handle
    /// must exist (EnsureHandle), or the DPI scale is not known yet and 1:1 is used.
    /// </summary>
    internal static class ScreenPlacement
    {
        private static Matrix FromDevice(Visual visual)
        {
            var source = PresentationSource.FromVisual(visual);
            return source != null && source.CompositionTarget != null
                ? source.CompositionTarget.TransformFromDevice
                : Matrix.Identity;
        }

        public static Point ToDips(Visual visual, Point pixels)
        {
            return FromDevice(visual).Transform(pixels);
        }

        public static Rect ToDips(Visual visual, System.Drawing.Rectangle pixels)
        {
            var m = FromDevice(visual);
            return new Rect(m.Transform(new Point(pixels.Left, pixels.Top)),
                            m.Transform(new Point(pixels.Right, pixels.Bottom)));
        }

        public static Rect WorkArea(Visual visual, Forms.Screen screen)
        {
            return ToDips(visual, screen.WorkingArea);
        }
    }
}
