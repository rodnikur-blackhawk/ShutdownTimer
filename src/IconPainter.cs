using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace ShutdownTimer
{
    /// <summary>Draws the app icon: a power symbol on a warm rounded tile (tray, window, setup and, at build time, app.ico).</summary>
    internal static class IconPainter
    {
        public static Bitmap Render(int size) { return Render(size, false); }

        /// <param name="paused">Tray while paused: a calm grey tile.</param>
        public static Bitmap Render(int size, bool paused)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
                float s = size;
                var rect = new RectangleF(s * 0.03f, s * 0.03f, s * 0.94f, s * 0.94f);
                Color a = paused ? Color.FromArgb(255, 0x9A, 0x9A, 0x9A) : Color.FromArgb(255, 0xFF, 0x7A, 0x59);
                Color b = paused ? Color.FromArgb(255, 0x5C, 0x5C, 0x5C) : Color.FromArgb(255, 0xC6, 0x28, 0x28);
                using (var path = Rounded(rect, s * 0.24f))
                using (var br = new LinearGradientBrush(new PointF(0, 0), new PointF(s, s), a, b))
                    g.FillPath(br, path);

                // Power symbol: an open ring with a bar through the gap.
                float cx = s / 2, cy = s * 0.53f, r = s * 0.235f, w = Math.Max(1.4f, s * 0.085f);
                using (var pen = new Pen(Color.White, w) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawArc(pen, cx - r, cy - r, r * 2, r * 2, -50, 280);
                    g.DrawLine(pen, cx, cy - r * 1.32f, cx, cy - r * 0.22f);
                }
            }
            return bmp;
        }

        public static Icon CreateIcon(int size, bool paused)
        {
            using (var b = Render(size, paused)) return Icon.FromHandle(b.GetHicon());
        }

        static GraphicsPath Rounded(RectangleF r, float rad)
        {
            float d = rad * 2;
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
