using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using NetworkTray7.Icons;

namespace NetworkTray7.Controls
{
    /// <summary>
    /// Draws an embedded .ico resource, choosing the frame that matches the
    /// control's real size in device pixels (DPI and scale transforms included)
    /// and aligning it to the pixel grid so it is drawn 1:1 when a frame fits.
    ///
    /// Usage: &lt;c:IconImage Source="Tray/Ethernet.ico" Width="16" Height="16" /&gt;
    /// The icon is drawn square, centred, as large as fits in the control.
    /// Without Width/Height it asks for 16x16 DIPs.
    /// </summary>
    public class IconImage : PixelAlignedElement
    {
        public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
            "Source", typeof(string), typeof(IconImage),
            new FrameworkPropertyMetadata(null,
                FrameworkPropertyMetadataOptions.AffectsRender,
                OnSourceChanged));

        private IconResource _icon;

        /// <summary>Embedded icon name relative to Assets, e.g. "Tray/Ethernet.ico".</summary>
        [Category("Common")]
        public string Source
        {
            get { return (string)GetValue(SourceProperty); }
            set { SetValue(SourceProperty, value); }
        }

        protected override bool HasImage
        {
            get { return _icon != null; }
        }

        private static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var self = (IconImage)d;
            var name = e.NewValue as string;
            self._icon = null;
            if (string.IsNullOrEmpty(name)) return;
            try
            {
                self._icon = IconResource.Get(name);
            }
            catch (Exception)
            {
                // Missing resource: draw nothing (keeps the designer alive).
                if (!DesignerProperties.GetIsInDesignMode(self)) throw;
            }
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            const double defaultSize = 16;
            return new Size(Math.Min(defaultSize, availableSize.Width), Math.Min(defaultSize, availableSize.Height));
        }

        protected override void OnRender(DrawingContext dc)
        {
            var size = RenderSize;
            if (_icon == null || size.Width <= 0 || size.Height <= 0) return;

            double scaleX, scaleY;
            Point origin;
            BeginRender(out scaleX, out scaleY, out origin);

            // Size of the square icon box in device pixels.
            int px = (int)Math.Floor(Math.Min(size.Width * scaleX, size.Height * scaleY) + 0.001);
            if (px < 1) return;

            var frame = _icon.GetBestFrame(px);
            DrawCentered(dc, frame.Bitmap, px, px, scaleX, scaleY, origin);
        }
    }
}
