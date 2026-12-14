using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using System.IO;

namespace Dexy
{
    sealed class EyeStudy : PanelForm
    {
        readonly LivingEye eye;
        readonly Font label, title;
        readonly Stopwatch transition = Stopwatch.StartNew();
        bool awake = true, enlarged, zoomFocus, showFocus;
        double from = 1;
        int hover = -1, pressed = -1;

        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try { Application.Run(new EyeStudy()); }
            catch (Exception e) { MessageBox.Show(e.Message,"Dexy eye study"); }
        }

        EyeStudy() : base("Dexy · Eye study",332,186)
        {
            var colors = Palette.For(true);
            colors.Bg = Color.FromArgb(23,25,27);
            colors.Accent = Color.FromArgb(103,222,196);
            SetPalette(colors);
            label = new Font(PickFont("Segoe UI Variable Text","Segoe UI"),13*s,FontStyle.Regular,GraphicsUnit.Pixel);
            title = new Font(label.FontFamily,33*s,FontStyle.Bold,GraphicsUnit.Pixel);
            eye = new LivingEye(this,s,Invalidate,()=>PointToScreen(new Point(Px(enlarged ? 166 : 256),Px(enlarged ? 168 : 72))));
            VisibleChanged += delegate { eye.Reset(Visible,awake); };
        }

        double Position
        {
            get { return from+((awake ? 1 : 0)-from)*LivingEye.Ease(transition.Elapsed.TotalSeconds/.32); }
        }

        int Footer { get { return enlarged ? 354 : 161; } }

        void ActivateControl(bool zoom)
        {
            if (zoom)
            {
                enlarged = !enlarged;
                ClientSize = new Size(Px(332),Px(Footer+25));
                var area = Screen.FromControl(this).WorkingArea;
                if (Bottom > area.Bottom) Top = Math.Max(area.Top,area.Bottom-Height);
            }
            else
            {
                from = Position;
                awake = !awake;
                transition.Restart();
                eye.Reset(Visible,awake);
            }
            Invalidate();
        }

        void Label(Graphics g, string text, RectangleF box, Font font, Color fg, Color bg)
        {
            TextRenderer.DrawText(g,text,font,Rectangle.Round(box),fg,bg,TextFormatFlags.VerticalCenter |
                TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g=e.Graphics;
            double t=Position;
            if (enlarged)
                eye.Draw(g,R(6,8,320,320),t);
            else
            {
                var idle=Color.FromArgb(46,49,53);
                var track=Palette.Lerp(idle,pal.Accent,(float)t);
                if (hover==0) track=Palette.Lerp(track,pal.Text,.055f);
                using (var path=Art.RoundRect(R(12,8,308,128),64*s))
                using (var brush=new SolidBrush(track))
                using (var pen=new Pen(Palette.Lerp(track,pal.Text,.16f),s))
                {
                    g.FillPath(brush,path);
                    g.DrawPath(pen,path);
                }
                bool on=t>=.5;
                float opacity=(float)Math.Abs(2*t-1);
                int x=on ? 23 : 119;
                Color ink=on ? pal.Bg : pal.Text;
                Label(g,on ? "Awake" : "Idle",R(x,37,190,44),title,Palette.Lerp(track,ink,opacity),track);
                Label(g,on ? "Following cursor" : "Resting",R(x,82,190,22),label,Palette.Lerp(track,ink,.82f*opacity),track);
                float cx=76+180*(float)t;
                float r=pressed==0 ? 51 : 54;
                using (var b=new SolidBrush(Color.FromArgb(40,Color.Black)))
                    g.FillEllipse(b,R(cx-r,75-r,2*r,2*r));
                eye.Draw(g,R(cx-r,72-r,2*r,2*r),t);
            }
            using (var pen=new Pen(Palette.Lerp(pal.Bg,pal.Text,.25f),s))
            using (var path=Art.RoundRect(R(23,Footer-11,52,22),5*s))
                g.DrawPath(pen,path);
            Label(g,"Space",R(23,Footer-11,52,22),label,pal.Muted,pal.Bg);
            Label(g,"to toggle",R(79,Footer-16,62,32),label,pal.Muted,pal.Bg);
            var tint=hover==1 ? pal.Accent : pal.Text;
            Label(g,enlarged ? "Actual size" : "Enlarge",R(208,Footer-16,78,32),label,tint,pal.Bg);
            using (var pen=new Pen(tint,1.6f*s))
            {
                g.DrawEllipse(pen,R(289,Footer-6,11,11));
                g.DrawLine(pen,299*s,(Footer+4)*s,304*s,(Footer+9)*s);
                g.DrawLine(pen,292*s,(Footer-.5f)*s,297*s,(Footer-.5f)*s);
                if (!enlarged) g.DrawLine(pen,294.5f*s,(Footer-3)*s,294.5f*s,(Footer+2)*s);
            }
            if (showFocus)
            {
                RectangleF box=zoomFocus ? R(198,Footer-18,118,36) :
                    enlarged ? R(3,5,326,326) : R(8,4,316,136);
                using (var pen=new Pen(pal.Text,s))
                using (var path=Art.RoundRect(box,zoomFocus ? 8*s : box.Height/2)) g.DrawPath(pen,path);
            }
        }

        int Hit(Point p)
        {
            return R(198,Footer-18,118,36).Contains(p) ? 1 :
                R(5,5,322,enlarged ? 326 : 134).Contains(p) ? 0 : -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h=Hit(e.Location);
            if (h==hover) return;
            hover=h;
            Cursor=h<0 ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e) { hover=-1; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button==MouseButtons.Left) { pressed=Hit(e.Location); showFocus=false; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button!=MouseButtons.Left) return;
            int h=Hit(e.Location);
            if (h>=0 && h==pressed) ActivateControl(h==1);
            pressed=-1;
            Invalidate();
        }

        protected override bool ProcessCmdKey(ref Message msg,Keys key)
        {
            if (key==Keys.Escape) { Close(); return true; }
            if (key==Keys.Tab || key==(Keys.Shift|Keys.Tab))
            {
                zoomFocus=showFocus ? !zoomFocus : key!=Keys.Tab;
                showFocus=true;
                Invalidate();
                return true;
            }
            if (key==Keys.Space || key==Keys.Enter || key==Keys.Z)
            {
                ActivateControl(key==Keys.Z || (key==Keys.Enter && showFocus && zoomFocus));
                return true;
            }
            return base.ProcessCmdKey(ref msg,key);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            eye.Dispose();
            title.Dispose();
            label.Dispose();
            base.OnFormClosed(e);
        }
    }
}
