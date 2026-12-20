using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows.Media.Imaging;

namespace NetworkTray7.Icons
{
    /// <summary>One image (one size, best colour depth) from an .ico file.</summary>
    public sealed class IconFrame
    {
        internal IconFrame(int size, int bitDepth, BitmapSource bitmap, byte[] iconData)
        {
            Size = size;
            BitDepth = bitDepth;
            Bitmap = bitmap;
            IconData = iconData;
        }

        /// <summary>Pixel size (icons are square; the larger side is used).</summary>
        public int Size { get; private set; }

        /// <summary>Colour depth of the source image (32 for alpha icons).</summary>
        public int BitDepth { get; private set; }

        /// <summary>Decoded, frozen bitmap.</summary>
        public BitmapSource Bitmap { get; private set; }

        /// <summary>A complete .ico file containing only this image.</summary>
        internal byte[] IconData { get; private set; }
    }

    /// <summary>
    /// An .ico file embedded in this assembly, decoded once and cached.
    /// Names are relative to the Assets folder and may use '/', '\' or '.':
    /// "Tray/Ethernet.ico" == "Tray.Ethernet.ico".
    /// A fully qualified manifest name ("NetworkTray7.Assets....") also works.
    ///
    /// For each size only the image with the highest colour depth is kept
    /// (the 32-bit alpha one when present); the 4/8-bit legacy images are dropped,
    /// so both WPF drawing and GDI tray icons always use the 32-bit variant.
    /// </summary>
    public sealed class IconResource
    {
        private const string Prefix = "NetworkTray7.Assets.";

        private static readonly Dictionary<string, IconResource> Cache =
            new Dictionary<string, IconResource>(StringComparer.OrdinalIgnoreCase);

        private static readonly Assembly ResourceAssembly = typeof(IconResource).Assembly;

        private readonly string _manifestName;
        private readonly IconFrame[] _frames;

        private IconResource(string manifestName, IconFrame[] frames)
        {
            _manifestName = manifestName;
            _frames = frames;
        }

        public string ManifestName { get { return _manifestName; } }

        /// <summary>One frame per size, smallest first, each at its best colour depth.</summary>
        public IList<IconFrame> Frames { get { return _frames; } }

        /// <summary>Loads (or returns the cached) icon. Throws if it does not exist.</summary>
        public static IconResource Get(string name)
        {
            var manifestName = ToManifestName(name);
            lock (Cache)
            {
                IconResource res;
                if (!Cache.TryGetValue(manifestName, out res))
                {
                    res = Load(manifestName);
                    Cache[manifestName] = res;
                }
                return res;
            }
        }

        /// <summary>Opens the raw, unfiltered .ico stream.</summary>
        public static Stream OpenStream(string name)
        {
            var manifestName = ToManifestName(name);
            var stream = ResourceAssembly.GetManifestResourceStream(manifestName);
            if (stream == null)
                throw new ArgumentException("Embedded icon not found: " + manifestName, "name");
            return stream;
        }

        /// <summary>
        /// An icon for <see cref="System.Windows.Window.Icon"/>. Given a frame of an
        /// icon decoder, WPF picks the best image of the file for each use: the
        /// caption's small icon and the taskbar / Alt+Tab large icon.
        /// </summary>
        public static System.Windows.Media.ImageSource CreateWindowIcon(string name)
        {
            using (var stream = OpenStream(name))
            {
                var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                return decoder.Frames[0];
            }
        }

        /// <summary>
        /// Creates a GDI icon (for NotifyIcon etc.) from the best frame for the size.
        /// It is built from that frame alone, so GDI cannot fall back to a
        /// lower colour-depth image.
        /// </summary>
        public static System.Drawing.Icon CreateGdiIcon(string name, System.Drawing.Size size)
        {
            var frame = Get(name).GetBestFrame(Math.Max(size.Width, size.Height));
            using (var stream = new MemoryStream(frame.IconData, false))
                return new System.Drawing.Icon(stream, size);
        }

        /// <summary>
        /// Picks the frame to draw at <paramref name="pixelSize"/> device pixels:
        /// exact size if present, else the smallest larger one (downscaling looks
        /// better than upscaling), else the largest.
        /// </summary>
        public IconFrame GetBestFrame(int pixelSize)
        {
            IconFrame larger = null;
            foreach (var f in _frames) // sorted by size, ascending
            {
                if (f.Size == pixelSize) return f;
                if (f.Size > pixelSize && larger == null) larger = f;
            }
            return larger ?? _frames[_frames.Length - 1];
        }

        /// <summary>Assets-relative name ("Tray/Ethernet.ico") -> manifest resource name.</summary>
        internal static string ToManifestName(string name)
        {
            if (string.IsNullOrEmpty(name))
                throw new ArgumentNullException("name");
            var n = name.Trim().TrimStart('/', '\\').Replace('/', '.').Replace('\\', '.');
            if (n.StartsWith("Assets.", StringComparison.OrdinalIgnoreCase))
                n = n.Substring("Assets.".Length);
            return n.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) ? n : Prefix + n;
        }

        private struct DirEntry
        {
            public int Size;
            public int BitDepth;
            public int Index;
            public int Offset;
            public int Length;
        }

        private static IconResource Load(string manifestName)
        {
            byte[] data = ReadAll(manifestName);

            // ICONDIR: reserved(2) type(2) count(2), then 16-byte ICONDIRENTRYs.
            if (data.Length < 6 || BitConverter.ToUInt16(data, 2) != 1)
                throw new InvalidDataException("Not an icon file: " + manifestName);
            int count = BitConverter.ToUInt16(data, 4);

            // Best entry per size: highest colour depth, then the later entry.
            var best = new SortedDictionary<int, DirEntry>();
            for (int i = 0; i < count; i++)
            {
                int e = 6 + i * 16;
                if (e + 16 > data.Length) break;

                var entry = new DirEntry
                {
                    Index = i,
                    Length = BitConverter.ToInt32(data, e + 8),
                    Offset = BitConverter.ToInt32(data, e + 12),
                };
                if (entry.Offset < 0 || entry.Length <= 0 || entry.Offset + entry.Length > data.Length) continue;

                int w = data[e] == 0 ? 256 : data[e];
                int h = data[e + 1] == 0 ? 256 : data[e + 1];
                entry.Size = Math.Max(w, h);
                entry.BitDepth = ReadBitDepth(data, e, entry.Offset);

                DirEntry current;
                if (!best.TryGetValue(entry.Size, out current) || entry.BitDepth >= current.BitDepth)
                    best[entry.Size] = entry;
            }

            if (best.Count == 0)
                throw new InvalidDataException("Icon has no images: " + manifestName);

            var frames = new List<IconFrame>(best.Count);
            foreach (var entry in best.Values)
            {
                byte[] single = ExtractSingleImageIcon(data, entry);
                var decoder = new IconBitmapDecoder(new MemoryStream(single, false),
                    BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                BitmapSource bmp = decoder.Frames[0];
                if (bmp.CanFreeze) bmp.Freeze();
                frames.Add(new IconFrame(entry.Size, entry.BitDepth, bmp, single));
            }
            return new IconResource(manifestName, frames.ToArray());
        }

        /// <summary>
        /// The real colour depth: PNG images are 32-bit; for BMP images the
        /// BITMAPINFOHEADER's biBitCount is used (the directory field is often 0
        /// or wrong), falling back to the directory fields.
        /// </summary>
        private static int ReadBitDepth(byte[] data, int dirEntry, int imageOffset)
        {
            if (imageOffset + 8 <= data.Length &&
                data[imageOffset] == 0x89 && data[imageOffset + 1] == (byte)'P' &&
                data[imageOffset + 2] == (byte)'N' && data[imageOffset + 3] == (byte)'G')
                return 32;

            if (imageOffset + 16 <= data.Length && BitConverter.ToInt32(data, imageOffset) >= 40)
            {
                int bitCount = BitConverter.ToUInt16(data, imageOffset + 14);
                if (bitCount > 0) return bitCount;
            }

            int dirBpp = BitConverter.ToUInt16(data, dirEntry + 6);
            if (dirBpp > 0) return dirBpp;
            int colors = data[dirEntry + 2];
            return colors == 0 ? 32 : colors <= 2 ? 1 : colors <= 16 ? 4 : 8;
        }

        /// <summary>Builds a 1-image .ico file holding just this entry.</summary>
        private static byte[] ExtractSingleImageIcon(byte[] data, DirEntry entry)
        {
            const int headerSize = 6 + 16;
            var result = new byte[headerSize + entry.Length];

            // ICONDIR
            result[2] = 1;              // type = icon
            result[4] = 1;              // count = 1

            // ICONDIRENTRY: copy the original, fix bit count, length and offset.
            Buffer.BlockCopy(data, 6 + entry.Index * 16, result, 6, 16);
            WriteUInt16(result, 6 + 6, entry.BitDepth);
            WriteInt32(result, 6 + 8, entry.Length);
            WriteInt32(result, 6 + 12, headerSize);

            Buffer.BlockCopy(data, entry.Offset, result, headerSize, entry.Length);
            return result;
        }

        private static void WriteUInt16(byte[] buffer, int offset, int value)
        {
            buffer[offset] = (byte)value;
            buffer[offset + 1] = (byte)(value >> 8);
        }

        private static void WriteInt32(byte[] buffer, int offset, int value)
        {
            buffer[offset] = (byte)value;
            buffer[offset + 1] = (byte)(value >> 8);
            buffer[offset + 2] = (byte)(value >> 16);
            buffer[offset + 3] = (byte)(value >> 24);
        }

        private static byte[] ReadAll(string manifestName)
        {
            using (var stream = ResourceAssembly.GetManifestResourceStream(manifestName))
            {
                if (stream == null)
                    throw new ArgumentException("Embedded icon not found: " + manifestName);
                var data = new byte[stream.Length];
                int read = 0;
                while (read < data.Length)
                {
                    int n = stream.Read(data, read, data.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
                return data;
            }
        }
    }
}
