using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows.Media.Imaging;

namespace NetworkTray7.Icons
{
    /// <summary>
    /// A bitmap embedded in several pixel sizes, one per DPI, as
    /// "&lt;base&gt;.96.png", "&lt;base&gt;.120.png", "&lt;base&gt;.144.png" (and ".192.png").
    /// Base names are relative to Assets, like icon names:
    /// "Expander/Collapsed.Idle" -> NetworkTray7.Assets.Expander.Collapsed.Idle.96.png ...
    /// Decoded once and cached.
    /// </summary>
    public sealed class ScaledImageResource
    {
        private static readonly int[] KnownDpis = { 96, 120, 144, 192 };

        private static readonly Dictionary<string, ScaledImageResource> Cache =
            new Dictionary<string, ScaledImageResource>(StringComparer.OrdinalIgnoreCase);

        private static readonly Assembly ResourceAssembly = typeof(ScaledImageResource).Assembly;

        private sealed class Variant
        {
            public int Dpi;
            public BitmapSource Bitmap;
        }

        private readonly Variant[] _variants;   // ascending DPI
        private readonly double _baseWidth;     // size at 96 DPI, in pixels (= DIPs)
        private readonly double _baseHeight;

        private ScaledImageResource(Variant[] variants)
        {
            _variants = variants;
            var v = variants[0];
            _baseWidth = v.Bitmap.PixelWidth * 96.0 / v.Dpi;
            _baseHeight = v.Bitmap.PixelHeight * 96.0 / v.Dpi;
        }

        /// <summary>Loads (or returns the cached) image. Throws if no variant exists.</summary>
        public static ScaledImageResource Get(string baseName)
        {
            var manifestBase = IconResource.ToManifestName(baseName);
            lock (Cache)
            {
                ScaledImageResource res;
                if (!Cache.TryGetValue(manifestBase, out res))
                {
                    res = Load(manifestBase);
                    Cache[manifestBase] = res;
                }
                return res;
            }
        }

        /// <summary>
        /// Picks the bitmap for a device scale (1.0 = 96 DPI) and the size to draw it
        /// at in device pixels. An exact DPI match is drawn 1:1; otherwise the next
        /// larger variant (or the largest) is scaled to the 96 DPI size times the scale.
        /// </summary>
        public BitmapSource Select(double scaleX, double scaleY, out int pixelWidth, out int pixelHeight)
        {
            double targetDpi = 96 * Math.Max(scaleX, scaleY);

            Variant chosen = null;
            foreach (var v in _variants)
            {
                if (Math.Abs(v.Dpi - targetDpi) < 1)
                {
                    pixelWidth = v.Bitmap.PixelWidth;
                    pixelHeight = v.Bitmap.PixelHeight;
                    return v.Bitmap;
                }
                if (chosen == null && v.Dpi > targetDpi) chosen = v;
            }
            chosen = chosen ?? _variants[_variants.Length - 1];

            pixelWidth = Math.Max(1, (int)Math.Round(_baseWidth * scaleX));
            pixelHeight = Math.Max(1, (int)Math.Round(_baseHeight * scaleY));
            return chosen.Bitmap;
        }

        private static ScaledImageResource Load(string manifestBase)
        {
            var variants = new List<Variant>();
            foreach (int dpi in KnownDpis)
            {
                using (var stream = ResourceAssembly.GetManifestResourceStream(manifestBase + "." + dpi + ".png"))
                {
                    if (stream == null) continue;
                    var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    BitmapSource bmp = decoder.Frames[0];
                    if (bmp.CanFreeze) bmp.Freeze();
                    variants.Add(new Variant { Dpi = dpi, Bitmap = bmp });
                }
            }
            if (variants.Count == 0)
                throw new ArgumentException("Embedded image not found: " + manifestBase + ".<dpi>.png");
            return new ScaledImageResource(variants.ToArray());
        }
    }
}
