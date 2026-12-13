// Vector artwork: the eye mark, app icon, tray icons and .ico writer.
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
        static readonly Color BrandA = Color.FromArgb(55, 55, 55);
        static readonly Color BrandB = Color.FromArgb(6, 6, 6);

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

        static float Lerp(float a, float b, float t) { return a + (b - a) * t; }

        static PointF Bez(PointF p0, PointF p1, PointF p2, PointF p3, float t)
        {
            float u = 1 - t;
            float a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, d = t * t * t;
            return new PointF(a * p0.X + b * p1.X + c * p2.X + d * p3.X, a * p0.Y + b * p1.Y + c * p2.Y + d * p3.Y);
        }

        // An eye inside r. open = 0 is a closed, sleeping eye with lashes; open = 1 is wide open.
        public static void DrawEye(Graphics g, RectangleF r, float open, Color stroke, Color iris, Color glint, float width)
        {
            open = Math.Max(0, Math.Min(1, open));
            float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, hw = r.Width / 2;
            float k = (r.Height / 2) / 0.75f; // cubic control offset that peaks at r.Height / 2
            float upper = cy + k * Lerp(0.42f, -1f, open);
            float lower = cy + k * Lerp(0.42f, 1f, open);
            var left = new PointF(cx - hw, cy);
            var right = new PointF(cx + hw, cy);
            var u1 = new PointF(cx - hw * 0.45f, upper);
            var u2 = new PointF(cx + hw * 0.45f, upper);
            var l1 = new PointF(cx - hw * 0.45f, lower);
            var l2 = new PointF(cx + hw * 0.45f, lower);

            using (var path = new GraphicsPath())
            {
                path.AddBezier(left, u1, u2, right);
                path.AddBezier(right, l2, l1, left);
                path.CloseFigure();

                if (open > 0.02f)
                {
                    GraphicsState state = g.Save();
                    g.SetClip(path, CombineMode.Intersect);
                    float pr = r.Height * 0.36f;
                    using (var b = new SolidBrush(iris)) g.FillEllipse(b, cx - pr, cy - pr, pr * 2, pr * 2);
                    float gr = pr * 0.34f;
                    using (var b = new SolidBrush(Color.FromArgb((int)(glint.A * open), glint)))
                        g.FillEllipse(b, cx + pr * 0.12f, cy - pr * 0.62f, gr * 2, gr * 2);
                    g.Restore(state);
                }

                using (var pen = new Pen(stroke, width))
                {
                    pen.LineJoin = LineJoin.Round;
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawPath(pen, path);
                }
            }

            float lash = 1 - open * 2.5f;
            if (lash > 0)
            {
                using (var pen = new Pen(Color.FromArgb((int)(stroke.A * lash), stroke), width))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    float len = r.Height * 0.30f;
                    float[] ts = { 0.22f, 0.5f, 0.78f };
                    float[] dx = { -0.6f, 0f, 0.6f };
                    for (int i = 0; i < 3; i++)
                    {
                        PointF p = Bez(left, l1, l2, right, ts[i]);
                        float n = (float)Math.Sqrt(dx[i] * dx[i] + 1);
                        float nx = dx[i] / n, ny = 1 / n;
                        g.DrawLine(pen, p.X + nx * width * 0.8f, p.Y + ny * width * 0.8f, p.X + nx * len, p.Y + ny * len);
                    }
                }
            }
        }

        public static void DrawAppIcon(Graphics g, float size)
        {
            var r = new RectangleF(0, 0, size, size);
            float inset = size >= 32 ? size * 0.04f : 0;
            r.Inflate(-inset, -inset);
            using (var path = RoundRect(r, r.Width * 0.24f))
            using (var b = new LinearGradientBrush(r, BrandA, BrandB, 45f))
                g.FillPath(b, path);
            float ew = r.Width * 0.68f, eh = ew * 0.6f;
            var er = new RectangleF(r.X + (r.Width - ew) / 2, r.Y + (r.Height - eh) / 2, ew, eh);
            DrawEye(g, er, 1f, Color.White, Color.White, BrandB, Math.Max(1.25f, size * 0.07f));
        }

        // Tray: use the taskbar contrast for both eye states.
        public static void DrawTray(Graphics g, float size, bool on, bool darkTaskbar)
        {
            Color c = darkTaskbar ? Color.FromArgb(235, 255, 255, 255) : Color.FromArgb(230, 28, 28, 28);
            float ew = size * 0.84f, eh = ew * 0.6f;
            var er = new RectangleF((size - ew) / 2, (size - eh) / 2 - (on ? 0 : size * 0.1f), ew, eh);
            DrawEye(g, er, on ? 1f : 0f, c, c, darkTaskbar ? Color.Black : Color.White, Math.Max(1.4f, size * 0.1f));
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
