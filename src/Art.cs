// The app icon, made in the Icon Design project, and the tray icons, drawn here.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;

namespace Dexy
{
    static class Art
    {
        public static void Smooth(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // An eye inside a size x size square: open when on, closed when off.
        static void DrawEye(Graphics g, float size, bool on, Color color, float width)
        {
            float u = size / 24;
            using (var pen = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var brush = new SolidBrush(color))
            using (var eye = new GraphicsPath())
            {
                if (on)
                {
                    eye.AddBezier(2 * u, 12 * u, 7 * u, 3 * u, 17 * u, 3 * u, 22 * u, 12 * u);
                    eye.AddBezier(22 * u, 12 * u, 17 * u, 21 * u, 7 * u, 21 * u, 2 * u, 12 * u);
                    eye.CloseFigure();
                    g.FillEllipse(brush, 8.2f * u, 8.2f * u, 7.6f * u, 7.6f * u);
                }
                else
                {
                    eye.AddBezier(2 * u, 9 * u, 7 * u, 17 * u, 17 * u, 17 * u, 22 * u, 9 * u);
                    g.DrawLine(pen, 12 * u, 15 * u, 12 * u, 19 * u);
                    g.DrawLine(pen, 6 * u, 13.4f * u, 4 * u, 16.6f * u);
                    g.DrawLine(pen, 18 * u, 13.4f * u, 20 * u, 16.6f * u);
                }
                g.DrawPath(pen, eye);
            }
        }

        // Tray: use the taskbar contrast for both states.
        public static void DrawTray(Graphics g, float size, bool on, bool darkTaskbar)
        {
            Color c = darkTaskbar ? Color.FromArgb(235, 255, 255, 255) : Color.FromArgb(230, 28, 28, 28);
            DrawEye(g, size, on, c, Math.Max(1.3f, size * 0.08f));
        }

        public static Icon LoadAppIcon()
        {
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Dexy.ico"))
                    return s == null ? null : new Icon(s);
            }
            catch { return null; }
        }

        // A transparent size x size bitmap with draw's artwork on it.
        public static Bitmap Render(int size, Action<Graphics> draw)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                Smooth(g);
                g.Clear(Color.Transparent);
                draw(g);
            }
            return bmp;
        }
    }
}
