// Vector artwork: the cup mark, app icon, tray icons and .ico writer.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;

namespace Dexy
{
    static class Art
    {
        static readonly Color Tile = Color.FromArgb(240, 144, 63);
        static readonly Color Ink = Color.FromArgb(28, 16, 6);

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

        // A coffee cup inside a size x size square: full and steaming when on, an empty outline when off.
        static void DrawCup(Graphics g, float x, float y, float size, bool on, Color color, float width)
        {
            float u = size / 24;
            using (var pen = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var cup = new GraphicsPath())
            {
                float left = x + 3 * u, right = x + 17 * u, top = y + 9 * u, bottom = y + 21 * u, d = 9 * u;
                cup.AddLine(left, top, right, top);
                cup.AddArc(right - d, bottom - d, d, d, 0, 90);
                cup.AddArc(left, bottom - d, d, d, 90, 90);
                cup.CloseFigure();
                if (on)
                {
                    using (var brush = new SolidBrush(color)) g.FillPath(brush, cup);
                    g.DrawLine(pen, x + 7.5f * u, y + 2.5f * u, x + 7.5f * u, y + 5 * u);
                    g.DrawLine(pen, x + 12.5f * u, y + 2.5f * u, x + 12.5f * u, y + 5 * u);
                }
                g.DrawPath(pen, cup);
                g.DrawArc(pen, x + 13.5f * u, y + 10.5f * u, 7.5f * u, 6.5f * u, -80, 160);
            }
        }

        public static void DrawAppIcon(Graphics g, float size)
        {
            var r = new RectangleF(0, 0, size, size);
            float inset = size >= 32 ? size * 0.04f : 0;
            r.Inflate(-inset, -inset);
            using (var path = RoundRect(r, r.Width * 0.24f))
            using (var b = new SolidBrush(Tile))
                g.FillPath(b, path);
            float cup = r.Width * 0.62f;
            DrawCup(g, r.X + (r.Width - cup) / 2, r.Y + (r.Height - cup) / 2 - cup * 0.01f, cup, true, Ink, Math.Max(1.1f, cup * 0.075f));
        }

        // Tray: use the taskbar contrast for both states.
        public static void DrawTray(Graphics g, float size, bool on, bool darkTaskbar)
        {
            Color c = darkTaskbar ? Color.FromArgb(235, 255, 255, 255) : Color.FromArgb(230, 28, 28, 28);
            DrawCup(g, 0, 0, size, on, c, Math.Max(1.3f, size * 0.08f));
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

        public static Bitmap Render(int size) { return Render(size, g => DrawAppIcon(g, size)); }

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

        // Multi-size .ico: 32-bit DIB frames, PNG for 256px.
        public static byte[] BuildIco(int[] sizes)
        {
            var images = new List<byte[]>();
            foreach (int sz in sizes)
                using (var bmp = Render(sz)) images.Add(sz >= 256 ? Png(bmp) : Dib(bmp));

            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                byte dim = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
                w.Write(dim); w.Write(dim); w.Write((byte)0); w.Write((byte)0);
                w.Write((short)1); w.Write((short)32);
                w.Write(images[i].Length); w.Write(offset);
                offset += images[i].Length;
            }
            foreach (var img in images) w.Write(img);
            w.Flush();
            return ms.ToArray();
        }

        static byte[] Png(Bitmap bmp)
        {
            using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); return ms.ToArray(); }
        }

        static byte[] Dib(Bitmap bmp)
        {
            int w = bmp.Width, h = bmp.Height;
            var ms = new MemoryStream();
            var bw = new BinaryWriter(ms);
            bw.Write(40); bw.Write(w); bw.Write(h * 2); bw.Write((short)1); bw.Write((short)32);
            bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
            for (int y = h - 1; y >= 0; y--)
                for (int x = 0; x < w; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    bw.Write(c.B); bw.Write(c.G); bw.Write(c.R); bw.Write(c.A);
                }
            int stride = ((w + 31) / 32) * 4;
            for (int y = h - 1; y >= 0; y--)
            {
                var row = new byte[stride];
                for (int x = 0; x < w; x++)
                    if (bmp.GetPixel(x, y).A == 0) row[x >> 3] |= (byte)(0x80 >> (x & 7));
                bw.Write(row);
            }
            bw.Flush();
            return ms.ToArray();
        }
    }
}
