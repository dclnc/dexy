// Dexy: keeps the system and display awake while switched on.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Dexy")]
[assembly: AssemblyProduct("Dexy")]
[assembly: AssemblyDescription("Keeps your PC and screen awake.")]
[assembly: AssemblyCompany("Dexy")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace Dexy
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            string cmd = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "";
            bool created;
            using (var mutex = new Mutex(false, Ipc.Instance, out created))
            {
                if (!created)
                {
                    // Already running: forward the command and leave.
                    switch (cmd)
                    {
                        case "--on": return Forward(Ipc.On);
                        case "--off": return Forward(Ipc.Off);
                        case "--toggle": return Forward(Ipc.Toggle);
                        case "--quit": return Forward(Ipc.Quit);
                        case "--tray": return 0;
                        default:
                            Native.AllowSetForegroundWindow(-1);
                            return Forward(Ipc.Show);
                    }
                }
                if (cmd == "--quit") return 0;
                if (cmd == "--off")
                {
                    if (Settings.Get("Awake", 0) == 1) Settings.Set("Awake", 0);
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var form = new MainForm();
                if (cmd == "--on") form.SetAwake(true);
                else if (cmd == "--toggle") form.SetAwake(!form.Awake);
                else if (cmd != "--tray") form.ShowMain();
                Application.Run();
                GC.KeepAlive(mutex);
            }
            return 0;
        }

        static int Forward(string name)
        {
            // The first process creates its mutex before the form registers command events.
            var timer = Stopwatch.StartNew();
            while (!Ipc.Signal(name))
            {
                if (timer.ElapsedMilliseconds >= 5000) return 1;
                Thread.Sleep(25);
            }
            return 0;
        }
    }

    static class Power
    {
        const uint Continuous = 0x80000000, SystemRequired = 0x1, DisplayRequired = 0x2;

        // Must run on a thread that lives as long as the app (the UI thread).
        public static void Apply(bool on)
        {
            Native.SetThreadExecutionState(on ? Continuous | SystemRequired | DisplayRequired : Continuous);
        }
    }

    sealed class MainForm : Form
    {
        const int IdMain = 0, IdStart = 1, IdTheme = 2;
        static readonly string[] ThemeNames = { "Auto", "Light", "Dark" };

        readonly float s;
        readonly Font labelFont;
        readonly System.Windows.Forms.Timer anim = new System.Windows.Forms.Timer();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly ToolTip tip = new ToolTip();
        readonly MenuItem miAwake;
        readonly List<EventWaitHandle> events = new List<EventWaitHandle>();
        readonly RectangleF rEye, rMain, rStart, rStartHit, rTheme;

        Palette pal;
        int themeMode; // 0 auto, 1 light, 2 dark
        bool awake, startup, quitting, showFocus;
        float aMain, aStart;
        long lastTick;
        int hover = -1, pressed = -1, focus = -1;
        IntPtr hOn, hOff;

        public bool Awake { get { return awake; } }

        public MainForm()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) s = g.DpiX / 96f;

            Text = "Dexy";
            Icon = Art.LoadAppIcon() ?? Icon;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false; // closing already tucks Dexy into the tray
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(Px(300), Px(340));
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            labelFont = new Font(PickFont(), 13f * s, FontStyle.Regular, GraphicsUnit.Pixel);

            rEye = R(102, 56, 96, 56);
            rMain = R(76, 146, 148, 80);
            rStart = R(24, 293, 40, 22);
            rStartHit = R(16, 284, 196, 40);
            rTheme = R(240, 286, 36, 36);

            themeMode = Math.Max(0, Math.Min(2, Settings.Get("Theme", 0)));
            awake = Settings.Get("Awake", 0) == 1;
            try { Startup.Repair(Application.ExecutablePath); } catch { }
            startup = Startup.IsEnabled();
            aMain = awake ? 1 : 0;
            aStart = startup ? 1 : 0;

            anim.Interval = 10;
            anim.Tick += OnAnim;

            var menu = new ContextMenu();
            miAwake = new MenuItem("Awake", delegate { SetAwake(!awake); });
            miAwake.Checked = awake;
            menu.MenuItems.Add(miAwake);
            menu.MenuItems.Add(new MenuItem("Open", delegate { ShowMain(); }));
            menu.MenuItems.Add("-");
            menu.MenuItems.Add(new MenuItem("Quit", delegate { Quit(); }));
            tray.ContextMenu = menu;
            tray.MouseClick += (o, e) => { if (e.Button == MouseButtons.Left) ShowMain(); };

            ApplyTheme();
            Power.Apply(awake);
            tray.Visible = true;

            IntPtr h = Handle; // create the window now so commands work while hidden in the tray
            Listen(Ipc.Show, ShowMain);
            Listen(Ipc.On, () => SetAwake(true));
            Listen(Ipc.Off, () => SetAwake(false));
            Listen(Ipc.Toggle, () => SetAwake(!awake));
            Listen(Ipc.Quit, Quit);
            SystemEvents.UserPreferenceChanged += OnPrefChanged;
        }

        int Px(float v) { return (int)Math.Round(v * s); }
        RectangleF R(float x, float y, float w, float h) { return new RectangleF(x * s, y * s, w * s, h * s); }

        static string PickFont()
        {
            foreach (var name in new[] { "Segoe UI Variable Text", "Segoe UI" })
                using (var f = new Font(name, 10f))
                    if (f.Name == name) return name;
            return SystemFonts.MessageBoxFont.Name;
        }

        void Listen(string name, Action action)
        {
            try
            {
                bool created;
                var ev = new EventWaitHandle(false, EventResetMode.AutoReset, name, out created);
                events.Add(ev);
                ThreadPool.RegisterWaitForSingleObject(ev, delegate
                {
                    try { if (IsHandleCreated && !IsDisposed) BeginInvoke(action); } catch { }
                }, null, Timeout.Infinite, false);
            }
            catch { }
        }

        // ---- state ----

        public void ShowMain()
        {
            if (!Visible)
            {
                aMain = awake ? 1 : 0;
                aStart = startup ? 1 : 0;
                Show();
            }
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        public void SetAwake(bool on)
        {
            awake = on;
            Power.Apply(on);
            Settings.Set("Awake", on ? 1 : 0);
            miAwake.Checked = on;
            UpdateTray();
            Animate();
        }

        void SetStartup(bool on)
        {
            try
            {
                if (on) Startup.Enable(Application.ExecutablePath);
                else Startup.Disable();
            }
            catch { }
            startup = Startup.IsEnabled();
            Animate();
        }

        void CycleTheme()
        {
            themeMode = (themeMode + 1) % 3;
            Settings.Set("Theme", themeMode);
            ApplyTheme();
            if (hover == IdTheme) ShowTip();
        }

        void Press(int id)
        {
            if (id == IdMain) SetAwake(!awake);
            else if (id == IdStart) SetStartup(!startup);
            else if (id == IdTheme) CycleTheme();
        }

        public void Quit()
        {
            if (quitting) return;
            quitting = true;
            Power.Apply(false); // keeps the saved preference; only releases the request
            tray.Visible = false;
            SystemEvents.UserPreferenceChanged -= OnPrefChanged;
            Application.Exit();
        }

        // ---- theme & tray ----

        void ApplyTheme()
        {
            bool dark = themeMode == 2 || (themeMode == 0 && ThemeInfo.AppsDark());
            pal = Palette.For(dark);
            BackColor = pal.Bg;
            if (IsHandleCreated) ThemeInfo.ApplyTitleBar(Handle, pal);
            Native.SetMenuTheme(dark);
            BuildTrayIcons();
            Invalidate();
        }

        void OnPrefChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category != UserPreferenceCategory.General && e.Category != UserPreferenceCategory.Color &&
                e.Category != UserPreferenceCategory.VisualStyle) return;
            try { if (IsHandleCreated) BeginInvoke((MethodInvoker)ApplyTheme); } catch { }
        }

        void BuildTrayIcons()
        {
            bool dark = ThemeInfo.TaskbarDark();
            int sz = SystemInformation.SmallIconSize.Width;
            IntPtr oldOn = hOn, oldOff = hOff;
            hOn = MakeIcon(sz, true, dark);
            hOff = MakeIcon(sz, false, dark);
            UpdateTray();
            if (oldOn != IntPtr.Zero) Native.DestroyIcon(oldOn);
            if (oldOff != IntPtr.Zero) Native.DestroyIcon(oldOff);
        }

        static IntPtr MakeIcon(int sz, bool on, bool darkTaskbar)
        {
            using (var bmp = new Bitmap(sz, sz, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    Art.DrawTray(g, sz, on, darkTaskbar);
                }
                return bmp.GetHicon();
            }
        }

        void UpdateTray()
        {
            IntPtr h = awake ? hOn : hOff;
            if (h != IntPtr.Zero) tray.Icon = Icon.FromHandle(h);
            tray.Text = awake ? "Dexy · On" : "Dexy · Off";
        }

        // ---- animation ----

        void Animate()
        {
            if (!Visible)
            {
                aMain = awake ? 1 : 0;
                aStart = startup ? 1 : 0;
                return;
            }
            lastTick = Stopwatch.GetTimestamp();
            anim.Start();
        }

        void OnAnim(object sender, EventArgs e)
        {
            long now = Stopwatch.GetTimestamp();
            float step = (now - lastTick) / (float)Stopwatch.Frequency / 0.2f;
            lastTick = now;
            float tm = awake ? 1 : 0, ts = startup ? 1 : 0;
            aMain = Toward(aMain, tm, step);
            aStart = Toward(aStart, ts, step);
            if (aMain == tm && aStart == ts) anim.Stop();
            Invalidate();
        }

        static float Toward(float v, float target, float step)
        {
            return v < target ? Math.Min(target, v + step) : Math.Max(target, v - step);
        }

        static float Ease(float t) { return t * t * (3 - 2 * t); }

        // ---- painting ----

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(pal.Bg);

            float m = Ease(aMain), st = Ease(aStart);

            // soft glow under the main switch while on
            if (m > 0.01f)
            {
                for (int i = 6; i >= 1; i--)
                {
                    RectangleF gr = rMain;
                    float inf = i * 3.2f * s;
                    gr.Inflate(inf, inf);
                    using (var p = Art.RoundRect(gr, gr.Height / 2))
                    using (var b = new SolidBrush(Color.FromArgb((int)(m * (pal.Dark ? 10 : 8)), pal.Accent)))
                        g.FillPath(b, p);
                }
            }

            Art.DrawEye(g, rEye, m, Palette.Lerp(pal.Muted, pal.Text, m), pal.Accent, Color.White, 3.2f * s);
            DrawSwitch(g, rMain, m, hover == IdMain, 8 * s);

            using (var pen = new Pen(pal.Divider, Math.Max(1f, s)))
                g.DrawLine(pen, 24 * s, 264 * s, ClientSize.Width - 24 * s, 264 * s);

            DrawSwitch(g, rStart, st, hover == IdStart, 3 * s);
            var labelRect = new Rectangle((int)(rStart.Right + 12 * s), (int)rStartHit.Y,
                                          (int)(rStartHit.Right - rStart.Right - 12 * s), (int)rStartHit.Height);
            TextRenderer.DrawText(g, "Start with Windows", labelFont, labelRect,
                hover == IdStart ? pal.Text : pal.Muted, pal.Bg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);

            DrawThemeButton(g);

            if (showFocus && focus >= 0 && ContainsFocus)
            {
                RectangleF fr = focus == IdMain ? rMain : focus == IdStart ? rStart : rTheme;
                fr.Inflate(4 * s, 4 * s);
                using (var pen = new Pen(pal.Focus, 2 * s))
                using (var p = Art.RoundRect(fr, fr.Height / 2))
                    g.DrawPath(pen, p);
            }
        }

        void DrawSwitch(Graphics g, RectangleF r, float t, bool hot, float pad)
        {
            Color off = hot ? pal.TrackHover : pal.Track;
            Color on = hot ? pal.AccentHover : pal.Accent;
            using (var p = Art.RoundRect(r, r.Height / 2))
            using (var b = new SolidBrush(Palette.Lerp(off, on, t)))
                g.FillPath(b, p);

            float d = r.Height - pad * 2;
            float x = r.X + pad + (r.Width - pad * 2 - d) * t;
            float y = r.Y + pad;
            using (var b = new SolidBrush(Color.FromArgb(pal.Dark ? 70 : 38, 0, 0, 0)))
                g.FillEllipse(b, x, y + Math.Max(1f, d * 0.05f), d, d);
            using (var b = new SolidBrush(Palette.Lerp(pal.KnobOff, Color.White, t)))
                g.FillEllipse(b, x, y, d, d);
        }

        void DrawThemeButton(Graphics g)
        {
            bool hot = hover == IdTheme;
            Color bg = hot ? pal.Surface : pal.Bg;
            if (hot) using (var b = new SolidBrush(bg)) g.FillEllipse(b, rTheme);

            Color c = hot ? pal.Text : pal.Muted;
            float cx = rTheme.X + rTheme.Width / 2, cy = rTheme.Y + rTheme.Height / 2, rr = 7 * s;
            using (var pen = new Pen(c, 1.6f * s))
            using (var br = new SolidBrush(c))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                if (themeMode == 0)
                {
                    g.DrawEllipse(pen, cx - rr, cy - rr, rr * 2, rr * 2);
                    g.FillPie(br, cx - rr, cy - rr, rr * 2, rr * 2, 90, 180);
                }
                else if (themeMode == 1)
                {
                    float cr = 3.8f * s;
                    g.FillEllipse(br, cx - cr, cy - cr, cr * 2, cr * 2);
                    for (int i = 0; i < 8; i++)
                    {
                        double a = i * Math.PI / 4;
                        float r1 = 6.6f * s, r2 = 9f * s, ca = (float)Math.Cos(a), sa = (float)Math.Sin(a);
                        g.DrawLine(pen, cx + ca * r1, cy + sa * r1, cx + ca * r2, cy + sa * r2);
                    }
                }
                else
                {
                    g.FillEllipse(br, cx - rr, cy - rr, rr * 2, rr * 2);
                    using (var cut = new SolidBrush(bg))
                        g.FillEllipse(cut, cx - rr * 0.3f, cy - rr * 1.4f, rr * 2, rr * 2);
                }
            }
        }

        // ---- input ----

        int Hit(Point p)
        {
            if (rMain.Contains(p)) return IdMain;
            if (rStartHit.Contains(p)) return IdStart;
            float dx = p.X - (rTheme.X + rTheme.Width / 2), dy = p.Y - (rTheme.Y + rTheme.Height / 2);
            if (dx * dx + dy * dy <= rTheme.Width * rTheme.Width / 4) return IdTheme;
            return -1;
        }

        void ShowTip()
        {
            tip.Show(ThemeNames[themeMode], this, (int)rTheme.X, (int)(rTheme.Y - 30 * s), 1500);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = Hit(e.Location);
            if (h == hover) return;
            hover = h;
            Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
            if (h == IdTheme) ShowTip(); else tip.Hide(this);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hover == -1) return;
            hover = -1;
            tip.Hide(this);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            pressed = Hit(e.Location);
            if (showFocus) { showFocus = false; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            int h = Hit(e.Location);
            if (h >= 0 && h == pressed) Press(h);
            pressed = -1;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Tab:
                    focus = (focus + 1) % 3; showFocus = true; Invalidate(); return true;
                case Keys.Shift | Keys.Tab:
                    focus = focus <= 0 ? 2 : focus - 1; showFocus = true; Invalidate(); return true;
                case Keys.Space:
                case Keys.Enter:
                    Press(focus < 0 ? IdMain : focus); return true;
                case Keys.Escape:
                    Hide(); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ---- window lifetime ----

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (pal != null) ThemeInfo.ApplyTitleBar(Handle, pal);
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            bool now = Startup.IsEnabled(); // may have been changed in Task Manager
            if (now != startup) { startup = now; Animate(); }
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (showFocus) { showFocus = false; Invalidate(); }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!quitting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true; // closing the window keeps Dexy in the tray
                Hide();
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            tray.Visible = false;
            tray.Dispose();
            anim.Dispose();
            if (hOn != IntPtr.Zero) Native.DestroyIcon(hOn);
            if (hOff != IntPtr.Zero) Native.DestroyIcon(hOff);
            hOn = hOff = IntPtr.Zero;
            SystemEvents.UserPreferenceChanged -= OnPrefChanged;
            Application.ExitThread(); // also covers sign-out / shutdown
        }
    }
}
