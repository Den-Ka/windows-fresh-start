using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace WindowsFreshStart
{
    // The app icon: a blue Fluent tile with three window panes and a green check in place of the fourth.
    // Drawn in code so the sidebar logo is sharp at any DPI; --write-icon renders the same drawing into WindowsFreshStart.ico.
    static class AppLogo
    {
        static Icon icon;

        // All sizes of the icon (the build embeds WindowsFreshStart.ico as a resource), for windows and dialogs.
        internal static Icon Icon
        {
            get
            {
                if (icon != null) return icon;
                try
                {
                    using (var stream = typeof(AppLogo).Assembly.GetManifestResourceStream("WindowsFreshStart.ico"))
                        if (stream != null) icon = new Icon(stream);
                }
                catch (ArgumentException) { }
                if (icon == null)
                    try { icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (ArgumentException) { }
                return icon;
            }
        }

        // Brand blue tile (the buttons' colour) with a gentle diagonal gradient; panes cast a soft shadow so the white
        // and the green stay apart from the blue even at small sizes.
        static readonly Color TileLight = Color.FromArgb(108, 182, 255), TileDark = Color.FromArgb(38, 120, 222);
        static readonly Color Check = Color.FromArgb(34, 197, 94), CheckDark = Color.FromArgb(21, 160, 72);

        internal static void Draw(Graphics g, RectangleF bounds)
        {
            float s = Math.Min(bounds.Width, bounds.Height);
            float x = bounds.X + (bounds.Width - s) / 2f, y = bounds.Y + (bounds.Height - s) / 2f;
            bool small = s < 28;
            var smoothing = g.SmoothingMode;
            var offset = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float inset = small ? 0 : s * 0.03f;
            var tile = new RectangleF(x + inset, y + inset, s - 2 * inset, s - 2 * inset);
            using (var fill = new LinearGradientBrush(tile, TileLight, TileDark, 45f)) FillRound(g, fill, tile, s * 0.22f);

            float grid = s * (small ? 0.78f : 0.72f), gap = s * (small ? 0.08f : 0.06f);
            float pane = (grid - gap) / 2f, left = x + (s - grid) / 2f, top = y + (s - grid) / 2f, radius = s * 0.06f;
            var panes = new[] {
                new RectangleF(left, top, pane, pane), new RectangleF(left + pane + gap, top, pane, pane),
                new RectangleF(left, top + pane + gap, pane, pane), new RectangleF(left + pane + gap, top + pane + gap, pane, pane)
            };
            if (!small)
            {
                // Soft shadow: a few widening, fading layers shifted down.
                for (int i = 3; i >= 1; i--)
                    using (var shade = new SolidBrush(Color.FromArgb(22, 10, 30, 90)))
                        foreach (var p in panes)
                        {
                            float grow = s * 0.008f * i;
                            FillRound(g, shade, new RectangleF(p.X - grow, p.Y - grow + s * 0.022f, p.Width + 2 * grow, p.Height + 2 * grow), radius + grow);
                        }
            }
            using (var white = new SolidBrush(Color.White))
                for (int i = 0; i < 3; i++) FillRound(g, white, panes[i], radius);
            var last = panes[3];
            using (var green = new LinearGradientBrush(last, Check, CheckDark, 90f)) FillRound(g, green, last, radius);
            using (var pen = new Pen(Color.White, Math.Max(1.3f, pane * 0.16f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(pen, new[] {
                    new PointF(last.X + pane * 0.25f, last.Y + pane * 0.52f),
                    new PointF(last.X + pane * 0.43f, last.Y + pane * 0.7f),
                    new PointF(last.X + pane * 0.76f, last.Y + pane * 0.33f)
                });
            g.SmoothingMode = smoothing;
            g.PixelOffsetMode = offset;
        }

        static void FillRound(Graphics g, Brush brush, RectangleF r, float radius)
        {
            using (var path = new GraphicsPath())
            {
                float d = Math.Max(1f, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
                path.AddArc(r.Left, r.Top, d, d, 180, 90);
                path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                g.FillPath(brush, path);
            }
        }

        internal static Bitmap Render(int size)
        {
            var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bitmap)) Draw(g, new RectangleF(0, 0, size, size));
            return bitmap;
        }

        static System.Windows.Media.ImageSource source;

        // The icon for WPF windows (every size of WindowsFreshStart.ico; Windows picks the one it needs).
        internal static System.Windows.Media.ImageSource Source
        {
            get
            {
                if (source != null) return source;
                try
                {
                    using (var stream = typeof(AppLogo).Assembly.GetManifestResourceStream("WindowsFreshStart.ico"))
                        if (stream != null)
                            source = System.Windows.Media.Imaging.BitmapFrame.Create(stream, System.Windows.Media.Imaging.BitmapCreateOptions.None,
                                System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                }
                catch (Exception) { source = null; }
                return source;
            }
        }

        // The logo drawn at the screen's pixel size, shown at `size` device-independent pixels.
        internal static System.Windows.Media.Imaging.BitmapSource Picture(int size)
        {
            using (var bitmap = Render((int)Math.Round(size * Ui.Scale)))
            using (var buffer = new MemoryStream())
            {
                bitmap.Save(buffer, ImageFormat.Png);
                buffer.Position = 0;
                return Ui.Picture(buffer, 0);
            }
        }

        // Multi-size .ico: 32-bit DIB frames (readable by every Icon API in .NET 4), PNG only for 256 px.
        internal static void WriteIcon(string path)
        {
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
            var frames = new List<byte[]>();
            foreach (int size in sizes)
                using (var bitmap = Render(size))
                using (var buffer = new MemoryStream())
                {
                    if (size >= 256) bitmap.Save(buffer, ImageFormat.Png);
                    else WriteDib(bitmap, buffer);
                    frames.Add(buffer.ToArray());
                }
            using (var file = new BinaryWriter(File.Create(path)))
            {
                file.Write((short)0);
                file.Write((short)1);
                file.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    file.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    file.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    file.Write((byte)0);
                    file.Write((byte)0);
                    file.Write((short)1);
                    file.Write((short)32);
                    file.Write(frames[i].Length);
                    file.Write(offset);
                    offset += frames[i].Length;
                }
                foreach (var frame in frames) file.Write(frame);
            }
        }

        // Icon DIB: header with doubled height, bottom-up BGRA pixels, then an all-zero AND mask (alpha does the masking).
        static void WriteDib(Bitmap bitmap, Stream stream)
        {
            int size = bitmap.Width;
            int maskStride = ((size + 31) / 32) * 4;
            var writer = new BinaryWriter(stream);
            writer.Write(40);
            writer.Write(size);
            writer.Write(size * 2);
            writer.Write((short)1);
            writer.Write((short)32);
            writer.Write(0);
            writer.Write(size * size * 4 + maskStride * size);
            writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(0);
            for (int y = size - 1; y >= 0; y--)
                for (int x = 0; x < size; x++)
                {
                    var c = bitmap.GetPixel(x, y);
                    writer.Write(c.B); writer.Write(c.G); writer.Write(c.R); writer.Write(c.A);
                }
            writer.Write(new byte[maskStride * size]);
            writer.Flush();
        }
    }
}
