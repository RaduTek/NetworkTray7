using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NetworkTray7.Controls
{
    /// <summary>
    /// Base for elements that draw a bitmap at an exact size in device pixels,
    /// centred and with its top-left corner on the pixel grid, so it is drawn 1:1
    /// when the bitmap has that size. Re-renders when the element moves to a
    /// different sub-pixel position or scale (DPI and render transforms included).
    /// </summary>
    public abstract class PixelAlignedElement : FrameworkElement
    {
        // Last device-space geometry we rendered for; re-render when it changes.
        private double _lastScaleX, _lastScaleY, _lastOriginX, _lastOriginY;

        static PixelAlignedElement()
        {
            SnapsToDevicePixelsProperty.OverrideMetadata(typeof(PixelAlignedElement), new FrameworkPropertyMetadata(true));
        }

        protected PixelAlignedElement()
        {
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            LayoutUpdated += OnLayoutUpdated;
        }

        /// <summary>False when there is nothing to draw (no need to track geometry).</summary>
        protected abstract bool HasImage { get; }

        protected override Size ArrangeOverride(Size finalSize)
        {
            return finalSize;
        }

        /// <summary>
        /// Call at the start of OnRender: returns the device geometry and remembers it,
        /// so a later move to another sub-pixel position triggers a re-render.
        /// </summary>
        protected void BeginRender(out double scaleX, out double scaleY, out Point origin)
        {
            ComputeDeviceGeometry(out scaleX, out scaleY, out origin);
            _lastScaleX = scaleX; _lastScaleY = scaleY;
            _lastOriginX = origin.X; _lastOriginY = origin.Y;
        }

        /// <summary>Draws the bitmap as pixelWidth x pixelHeight device pixels, centred and pixel-aligned.</summary>
        protected void DrawCentered(DrawingContext dc, BitmapSource bitmap, int pixelWidth, int pixelHeight,
                                    double scaleX, double scaleY, Point origin)
        {
            var size = RenderSize;
            double w = pixelWidth / scaleX, h = pixelHeight / scaleY;
            double x = SnapToPixel((size.Width - w) / 2, origin.X, scaleX);
            double y = SnapToPixel((size.Height - h) / 2, origin.Y, scaleY);
            dc.DrawImage(bitmap, new Rect(x, y, w, h));
        }

        /// <summary>Local DIP coordinate -> nearest one that lands on a device pixel.</summary>
        private static double SnapToPixel(double local, double originDevice, double scale)
        {
            double device = originDevice + local * scale;
            return (Math.Round(device) - originDevice) / scale;
        }

        /// <summary>
        /// Scale from this element's coordinates to device pixels, and where this
        /// element's origin lands in device pixels (relative to the window client).
        /// Scale is 1 while the element is not in a window.
        /// </summary>
        protected void ComputeDeviceGeometry(out double scaleX, out double scaleY, out Point origin)
        {
            scaleX = scaleY = 1;
            origin = new Point();

            var source = PresentationSource.FromVisual(this);
            if (source == null || source.CompositionTarget == null || source.RootVisual == null) return;

            Matrix m = source.CompositionTarget.TransformToDevice;
            var root = source.RootVisual;
            if (root != this && root.IsAncestorOf(this))
            {
                var toRoot = TransformToAncestor(root) as Transform;
                if (toRoot != null)
                    m = Matrix.Multiply(toRoot.Value, m);
            }

            scaleX = Math.Sqrt(m.M11 * m.M11 + m.M12 * m.M12);
            scaleY = Math.Sqrt(m.M21 * m.M21 + m.M22 * m.M22);
            if (scaleX <= 0 || double.IsNaN(scaleX)) scaleX = 1;
            if (scaleY <= 0 || double.IsNaN(scaleY)) scaleY = 1;
            origin = m.Transform(new Point());
        }

        // Render transforms and position changes don't trigger OnRender on their own;
        // check after each layout pass whether our device geometry moved.
        private void OnLayoutUpdated(object sender, EventArgs e)
        {
            if (!HasImage) return;
            double sx, sy;
            Point o;
            ComputeDeviceGeometry(out sx, out sy, out o);
            if (!Near(sx, _lastScaleX) || !Near(sy, _lastScaleY) || !Near(o.X, _lastOriginX) || !Near(o.Y, _lastOriginY))
                InvalidateVisual();
        }

        private static bool Near(double a, double b)
        {
            return Math.Abs(a - b) < 0.001;
        }
    }
}
