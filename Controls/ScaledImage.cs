using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using NetworkTray7.Icons;

namespace NetworkTray7.Controls
{
    /// <summary>
    /// Draws an embedded per-DPI bitmap set (see <see cref="ScaledImageResource"/>)
    /// at its natural size: the variant made for the current DPI, 1:1 on the pixel grid.
    ///
    /// Usage: &lt;c:ScaledImage Source="Expander/Collapsed.Idle" /&gt;
    /// The element sizes itself to the image (e.g. 15x15 DIPs at 96 DPI, 19x19 px at 120).
    /// </summary>
    public class ScaledImage : PixelAlignedElement
    {
        public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
            "Source", typeof(string), typeof(ScaledImage),
            new FrameworkPropertyMetadata(null,
                FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
                OnSourceChanged));

        private ScaledImageResource _image;

        public ScaledImage()
        {
            // The natural size depends on the DPI of the window we end up in.
            PresentationSource.AddSourceChangedHandler(this, (s, e) => InvalidateMeasure());
        }

        /// <summary>Base name relative to Assets, without the ".&lt;dpi&gt;.png" suffix, e.g. "Expander/Collapsed.Idle".</summary>
        [Category("Common")]
        public string Source
        {
            get { return (string)GetValue(SourceProperty); }
            set { SetValue(SourceProperty, value); }
        }

        protected override bool HasImage
        {
            get { return _image != null; }
        }

        private static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var self = (ScaledImage)d;
            var name = e.NewValue as string;
            self._image = null;
            if (string.IsNullOrEmpty(name)) return;
            try
            {
                self._image = ScaledImageResource.Get(name);
            }
            catch (Exception)
            {
                // Missing resource: draw nothing (keeps the designer alive).
                if (!DesignerProperties.GetIsInDesignMode(self)) throw;
            }
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            if (_image == null) return new Size();

            double scaleX, scaleY;
            Point origin;
            ComputeDeviceGeometry(out scaleX, out scaleY, out origin);

            int pw, ph;
            _image.Select(scaleX, scaleY, out pw, out ph);
            return new Size(pw / scaleX, ph / scaleY);
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (_image == null || RenderSize.Width <= 0 || RenderSize.Height <= 0) return;

            double scaleX, scaleY;
            Point origin;
            BeginRender(out scaleX, out scaleY, out origin);

            int pw, ph;
            var bitmap = _image.Select(scaleX, scaleY, out pw, out ph);
            DrawCentered(dc, bitmap, pw, ph, scaleX, scaleY, origin);
        }
    }
}
