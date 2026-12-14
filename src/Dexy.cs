// Dexy: keeps the system and display awake while switched on.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Dexy")]
[assembly: AssemblyDescription("Keeps your PC and screen awake.")]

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

    sealed class AwakeBadge : Form
    {
        readonly float scale;
        readonly System.Windows.Forms.Timer animation = new System.Windows.Forms.Timer { Interval = 50 };
        readonly Stopwatch clock = new Stopwatch();
        readonly Bitmap[] frames = new Bitmap[120];

        public AwakeBadge(float scale)
        {
            this.scale = scale;
            Text = "Dexy - Awake";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(Px(32), Px(32));
            animation.Tick += delegate { PaintDot(); };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                animation.Dispose();
                foreach (var frame in frames) if (frame != null) frame.Dispose();
            }
            base.Dispose(disposing);
        }

        int Px(int n) { return (int)Math.Round(n * scale); }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                // Layered + transparent passes clicks through, including to other processes.
                cp.ExStyle |= 0x80000 | 0x20 | 0x08000000 | 0x80; // layered, transparent, no activate, tool window
                return cp;
            }
        }

        public void UpdateVisibility(bool show)
        {
            if (!show)
            {
                animation.Stop();
                clock.Stop();
                Hide();
                return;
            }
            // The taskbar can rise above even a topmost window.
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + Px(2));
            if (!Visible) Show();
            clock.Start();
            PaintDot();
            animation.Start();
        }

        // Each RGB channel peaks a third of a cycle after the previous one.
        static int Channel(double hue)
        {
            return (int)Math.Round(255 * Math.Max(0, Math.Min(1, 2 - Math.Abs(hue))));
        }

        // Per-pixel alpha lets the glow fade into whatever is behind the dot.
        Bitmap RenderDot(double phase)
        {
            double hue = 6 * phase;
            int red = Channel(Math.Min(hue, 6 - hue)), green = Channel(hue - 2), blue = Channel(hue - 4);
            double pulse = 0.5 + 0.5 * Math.Cos(6 * Math.PI * phase);
            var bitmap = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                double dx = x + 0.5 - Width / 2.0, dy = y + 0.5 - Height / 2.0;
                double r = Math.Sqrt(dx * dx + dy * dy) / scale;
                double glow = (0.25 + 0.55 * pulse) * Math.Exp(-r * r / 42);
                // A thin shadow keeps the core visible on light backgrounds.
                double rim = 0.6 * Math.Exp(-Math.Pow((r - 5) / 0.95, 2));
                double core = Math.Max(0, Math.Min(1, (4 - r) * scale + 0.5));
                double light = core + (1 - core) * (1 - rim) * glow;
                double alpha = light + (1 - core) * rim;
                double brightness = (0.65 + 0.35 * pulse) * light / alpha;
                bitmap.SetPixel(x, y, Color.FromArgb((int)Math.Round(255 * alpha),
                    (int)(red * brightness), (int)(green * brightness), (int)(blue * brightness)));
            }
            return bitmap;
        }

        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr dest, IntPtr position, ref Size size,
            IntPtr source, ref Point origin, int key, ref int blend, int flags);

        void PaintDot()
        {
            // Cache the small bitmaps after the first cycle and skip missed ticks.
            int index = (int)(clock.ElapsedMilliseconds / animation.Interval % frames.Length);
            if (frames[index] == null) frames[index] = RenderDot((double)index / frames.Length);
            DrawFrame(frames[index]);
        }

        void DrawFrame(Bitmap dot)
        {
            IntPtr image = dot.GetHbitmap(Color.FromArgb(0));
            IntPtr dc = CreateCompatibleDC(IntPtr.Zero);
            IntPtr old = SelectObject(dc, image);
            try
            {
                Size size = dot.Size;
                Point origin = Point.Empty;
                int blend = 0x01FF0000; // AC_SRC_OVER, full opacity, AC_SRC_ALPHA
                if (!UpdateLayeredWindow(Handle, IntPtr.Zero, IntPtr.Zero, ref size, dc,
                    ref origin, 0, ref blend, 2))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            }
            finally
            {
                SelectObject(dc, old);
                DeleteDC(dc);
                DeleteObject(image);
                }
        }
    }

    sealed class MainForm : PanelForm
    {
        // Rows in screen and Tab order; each has a switch.
        const int IdMain = 0, IdBadge = 1, IdStart = 2, Rows = 3;
        static readonly string[] ThemeNames = { "Auto", "Light", "Dark" };

        readonly Font labelFont, titleFont;
        readonly AwakeBadge badge;
        readonly MenuItem miAwake, miTheme;
        readonly System.Windows.Forms.Timer anim = new System.Windows.Forms.Timer();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly List<EventWaitHandle> events = new List<EventWaitHandle>();
        readonly RectangleF rEye;
        readonly RectangleF[] rows, switches;
        readonly float[] shown = new float[Rows]; // each switch's animated position, 0 off to 1 on

        int themeMode; // 0 auto, 1 light, 2 dark
        bool awake, showBadge, startup, quitting, showFocus;
        long lastTick;
        int hover = -1, pressed = -1, focus = -1;
        IntPtr hOn, hOff;

        public bool Awake { get { return awake; } }

        public MainForm() : base("Dexy", 296, 162)
        {
            labelFont = new Font(PickFont("Segoe UI Variable Text", "Segoe UI"), 13f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            titleFont = new Font(labelFont.FontFamily, 21f * s, FontStyle.Bold, GraphicsUnit.Pixel);
            rEye = R(21, 22, 40, 24);
            rows = new[] { R(8, 0, 280, 70), R(8, 77, 280, 38), R(8, 115, 280, 38) };
            switches = new[] { R(216, 18, 60, 34), R(240, 86, 36, 20), R(240, 124, 36, 20) };

            badge = new AwakeBadge(s);
            showBadge = Settings.Get("Badge", 1) == 1;
            themeMode = Math.Max(0, Math.Min(2, Settings.Get("Theme", 2)));
            awake = Settings.Get("Awake", 0) == 1;
            try { Startup.Repair(Application.ExecutablePath); } catch { }
            startup = Startup.IsEnabled();
            SnapSwitches();

            anim.Interval = 10;
            anim.Tick += OnAnim;

            var menu = new ContextMenu();
            miAwake = new MenuItem("Awake", delegate { SetAwake(!awake); });
            miAwake.Checked = awake;
            menu.MenuItems.Add(miAwake);
            miTheme = new MenuItem("Theme");
            foreach (string name in ThemeNames)
                miTheme.MenuItems.Add(new MenuItem(name, (sender, e) => SetTheme(((MenuItem)sender).Index)));
            menu.MenuItems.Add(miTheme);
            menu.MenuItems.Add(new MenuItem("Open", delegate { ShowMain(); }));
            menu.MenuItems.Add("-");
            menu.MenuItems.Add(new MenuItem("Quit", delegate { Quit(); }));
            tray.ContextMenu = menu;
            tray.MouseClick += (o, e) => { if (e.Button == MouseButtons.Left) ShowMain(); };

            ApplyTheme();
            Power.Apply(awake);
            tray.Visible = true;
            UpdateBadge();

            if (!IsHandleCreated) CreateHandle(); // now, so commands work while hidden in the tray
            Listen(Ipc.Show, ShowMain);
            Listen(Ipc.On, () => SetAwake(true));
            Listen(Ipc.Off, () => SetAwake(false));
            Listen(Ipc.Toggle, () => SetAwake(!awake));
            Listen(Ipc.Quit, Quit);
            SystemEvents.UserPreferenceChanged += OnPrefChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        }

        void Listen(string name, MethodInvoker action)
        {
            try
            {
                bool created;
                var ev = new EventWaitHandle(false, EventResetMode.AutoReset, name, out created);
                events.Add(ev);
                ThreadPool.RegisterWaitForSingleObject(ev, delegate { Post(action); }, null, Timeout.Infinite, false);
            }
            catch { }
        }

        // Runs action on the UI thread; callers may be on other threads, or late while the window closes.
        void Post(MethodInvoker action)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(action); } catch (InvalidOperationException) { }
        }

        // ---- state ----

        bool IsOn(int id) { return id == IdMain ? awake : id == IdBadge ? showBadge : startup; }

        public void ShowMain()
        {
            if (!Visible)
            {
                SnapSwitches();
                Show();
            }
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        public void SetAwake(bool on)
        {
            awake = on;
            Power.Apply(on);
            UpdateBadge();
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

        void UpdateBadge() { badge.UpdateVisibility(!quitting && awake && showBadge); }

        void OnDisplayChanged(object sender, EventArgs e) { Post(UpdateBadge); }

        void SetTheme(int mode)
        {
            themeMode = mode;
            Settings.Set("Theme", themeMode);
            ApplyTheme();
        }

        void Press(int id)
        {
            if (id == IdMain) SetAwake(!awake);
            else if (id == IdStart) SetStartup(!startup);
            else if (id == IdBadge)
            {
                showBadge = !showBadge;
                Settings.Set("Badge", showBadge ? 1 : 0);
                UpdateBadge();
                Animate();
            }
        }

        public void Quit()
        {
            if (quitting) return;
            quitting = true;
            UpdateBadge();
            Power.Apply(false); // keeps the saved preference; only releases the request
            tray.Visible = false;
            Application.Exit();
        }

        // ---- theme & tray ----

        void ApplyTheme()
        {
            bool dark = themeMode == 2 || (themeMode == 0 && ThemeInfo.AppsDark());
            foreach (MenuItem item in miTheme.MenuItems) item.Checked = item.Index == themeMode;
            SetPalette(Palette.For(dark));
            Native.SetMenuTheme(dark);
            BuildTrayIcons();
        }

        void OnPrefChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.Desktop) Post(UpdateBadge); // the taskbar may have moved
            if (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.Color ||
                e.Category == UserPreferenceCategory.VisualStyle) Post(ApplyTheme);
        }

        void BuildTrayIcons()
        {
            bool dark = ThemeInfo.TaskbarDark();
            int sz = SystemInformation.SmallIconSize.Width;
            IntPtr oldOn = hOn, oldOff = hOff;
            hOn = MakeIcon(sz, true, dark);
            hOff = MakeIcon(sz, false, dark);
            UpdateTray();
            DestroyIcons(oldOn, oldOff);
        }

        static IntPtr MakeIcon(int sz, bool on, bool darkTaskbar)
        {
            using (var bmp = Art.Render(sz, g => Art.DrawTray(g, sz, on, darkTaskbar))) return bmp.GetHicon();
        }

        static void DestroyIcons(params IntPtr[] icons)
        {
            foreach (var h in icons) if (h != IntPtr.Zero) Native.DestroyIcon(h);
        }

        void UpdateTray()
        {
            IntPtr h = awake ? hOn : hOff;
            if (h != IntPtr.Zero) tray.Icon = Icon.FromHandle(h);
            tray.Text = awake ? "Dexy · On" : "Dexy · Off";
        }

        // ---- animation ----

        void SnapSwitches()
        {
            for (int i = 0; i < Rows; i++) shown[i] = IsOn(i) ? 1 : 0;
        }

        void Animate()
        {
            if (!Visible) { SnapSwitches(); return; }
            lastTick = Stopwatch.GetTimestamp();
            anim.Start();
        }

        void OnAnim(object sender, EventArgs e)
        {
            long now = Stopwatch.GetTimestamp();
            float step = (now - lastTick) / (float)Stopwatch.Frequency / 0.2f;
            lastTick = now;
            bool done = true;
            for (int i = 0; i < Rows; i++)
            {
                float target = IsOn(i) ? 1 : 0;
                shown[i] = shown[i] < target ? Math.Min(target, shown[i] + step) : Math.Max(target, shown[i] - step);
                done &= shown[i] == target;
            }
            if (done) anim.Stop();
            Invalidate();
        }

        static float Ease(float t) { return t * t * (3 - 2 * t); }

        // ---- painting ----

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;

            float m = Ease(shown[IdMain]);
            Art.DrawEye(g, rEye, m, Palette.Lerp(pal.Muted, pal.Text, m), pal.Text, pal.Bg, 2.3f * s);
            DrawLabel(g, awake ? "Awake" : "Idle", titleFont, 76, 10, 128, 29, pal.Text);
            DrawLabel(g, awake ? "Sleep prevented" : "Sleep allowed", labelFont, 77, 38, 132, 20, pal.Muted);

            using (var pen = new Pen(pal.Divider, Math.Max(1f, s)))
                g.DrawLine(pen, 18 * s, 70 * s, 278 * s, 70 * s);

            using (var pen = new Pen(pal.Muted, 1.4f * s))
            {
                // Monitor and window glyphs.
                using (var path = Art.RoundRect(R(21, 89, 16, 11), 2 * s)) g.DrawPath(pen, path);
                g.DrawLine(pen, 29 * s, 100 * s, 29 * s, 103 * s);
                g.DrawLine(pen, 25 * s, 103 * s, 33 * s, 103 * s);
                for (int i = 0; i < 4; i++)
                    g.DrawRectangle(pen, (22 + 8 * (i % 2)) * s, (127 + 8 * (i / 2)) * s, 5.5f * s, 5.5f * s);
            }
            DrawLabel(g, "Show awake dot", labelFont, 51, 77, 180, 38, pal.Text);
            DrawLabel(g, "Start with Windows", labelFont, 51, 115, 180, 38, pal.Text);

            for (int i = 0; i < Rows; i++)
                DrawSwitch(g, switches[i], Ease(shown[i]), hover == i, (i == IdMain ? 4 : 3) * s);

            if (showFocus && focus >= 0 && ContainsFocus)
            {
                RectangleF fr = switches[focus];
                fr.Inflate(4 * s, 4 * s);
                using (var pen = new Pen(pal.Text, 1.5f * s))
                using (var p = Art.RoundRect(fr, fr.Height / 2))
                    g.DrawPath(pen, p);
            }
        }

        void DrawLabel(Graphics g, string text, Font font, int x, int y, int w, int h, Color color)
        {
            TextRenderer.DrawText(g, text, font, Rectangle.Round(R(x, y, w, h)), color, pal.Bg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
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
            using (var b = new SolidBrush(Palette.Lerp(pal.KnobOff, pal.Bg, t)))
                g.FillEllipse(b, x, y, d, d);
        }

        // ---- input ----

        int Hit(Point p)
        {
            for (int i = 0; i < Rows; i++) if (rows[i].Contains(p)) return i;
            return -1;
        }

        void SetShowFocus(bool show)
        {
            if (showFocus == show) return;
            showFocus = show;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = Hit(e.Location);
            if (h == hover) return;
            hover = h;
            Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hover == -1) return;
            hover = -1;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            pressed = Hit(e.Location);
            SetShowFocus(false);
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
                    focus = (focus + 1) % Rows; showFocus = true; Invalidate(); return true;
                case Keys.Shift | Keys.Tab:
                    focus = focus <= 0 ? Rows - 1 : focus - 1; showFocus = true; Invalidate(); return true;
                case Keys.Space:
                case Keys.Enter:
                    Press(focus < 0 ? IdMain : focus); return true;
                case Keys.Escape:
                    Hide(); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ---- window lifetime ----

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            bool now = Startup.IsEnabled(); // may have been changed in Task Manager
            if (now != startup) { startup = now; Animate(); }
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            SetShowFocus(false);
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
            SystemEvents.UserPreferenceChanged -= OnPrefChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            tray.Visible = false;
            tray.Dispose();
            badge.Dispose();
            titleFont.Dispose();
            labelFont.Dispose();
            anim.Dispose();
            DestroyIcons(hOn, hOff);
            hOn = hOff = IntPtr.Zero;
            Application.ExitThread(); // also covers sign-out / shutdown
        }
    }
}
