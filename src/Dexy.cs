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
        const int FrameCount = 120;
        IntPtr dc, image, old;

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
                if (dc != IntPtr.Zero)
                {
                    SelectObject(dc, old);
                    DeleteDC(dc);
                    DeleteObject(image);
                    dc = IntPtr.Zero;
                }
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

        // Store the same 120 frames in a strip so each tick only changes the source offset.
        void BuildFrames()
        {
            int w = Width, h = Height;
            int[] pixels = new int[w * h * FrameCount];
            var colors = new Color[FrameCount];
            var pulses = new double[FrameCount];
            for (int i = 0; i < FrameCount; i++)
            {
                double phase = (double)i / FrameCount;
                double hue = 6 * phase;
                colors[i] = Color.FromArgb(Channel(Math.Min(hue, 6 - hue)), Channel(hue - 2), Channel(hue - 4));
                pulses[i] = 0.5 + 0.5 * Math.Cos(6 * Math.PI * phase);
            }

            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double dx = x + 0.5 - w / 2.0, dy = y + 0.5 - h / 2.0;
                double r = Math.Sqrt(dx * dx + dy * dy) / scale;
                double falloff = Math.Exp(-r * r / 42);
                double rim = 0.6 * Math.Exp(-Math.Pow((r - 5) / 0.95, 2));
                double core = Math.Max(0, Math.Min(1, (4 - r) * scale + 0.5));
                for (int i = 0; i < FrameCount; i++)
                {
                    double pulse = pulses[i];
                    double glow = (0.25 + 0.55 * pulse) * falloff;
                    double light = core + (1 - core) * (1 - rim) * glow;
                    double alpha = light + (1 - core) * rim;
                    double brightness = (0.65 + 0.35 * pulse) * light / alpha;
                    Color color = colors[i];
                    pixels[(i * h + y) * w + x] = Color.FromArgb((int)Math.Round(255 * alpha),
                        (int)(color.R * brightness), (int)(color.G * brightness), (int)(color.B * brightness)).ToArgb();
                }
            }

            using (var strip = new Bitmap(w, h * FrameCount, PixelFormat.Format32bppPArgb))
            {
                var data = strip.LockBits(new Rectangle(Point.Empty, strip.Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try { Marshal.Copy(pixels, 0, data.Scan0, pixels.Length); }
                finally { strip.UnlockBits(data); }
                image = strip.GetHbitmap(Color.FromArgb(0));
            }
            dc = CreateCompatibleDC(IntPtr.Zero);
            old = SelectObject(dc, image);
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
            if (dc == IntPtr.Zero) BuildFrames();
            int index = (int)(clock.ElapsedMilliseconds / animation.Interval % FrameCount);
            Size size = Size;
            Point origin = new Point(0, index * size.Height);
            int blend = 0x01FF0000; // AC_SRC_OVER, full opacity, AC_SRC_ALPHA
            if (!UpdateLayeredWindow(Handle, IntPtr.Zero, IntPtr.Zero, ref size,
                dc, ref origin, 0, ref blend, 2))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    sealed class MainForm : PanelForm
    {
        // Switches animate independently. The disclosure has no on/off state.
        const int IdMain = 0, IdBadge = 1, IdStart = 2, IdPrefs = 3, SwitchCount = 3;
        const int CompactHeight = 186, ExpandedHeight = 278;
        static readonly int[] TabOrder = { IdMain, IdPrefs, IdBadge, IdStart };
        static readonly string[] ThemeNames = { "Auto", "Light", "Dark" };

        readonly Font labelFont, titleFont;
        readonly AwakeBadge badge;
        LivingEye eye;
        readonly MenuItem miAwake, miTheme;
        readonly System.Windows.Forms.Timer anim = new System.Windows.Forms.Timer();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly List<EventWaitHandle> events = new List<EventWaitHandle>();
        bool expanded, switching;
        readonly RectangleF[] rows, switches;
        readonly float[] shown = new float[SwitchCount]; // each switch's animated position, 0 off to 1 on

        int themeMode; // 0 auto, 1 light, 2 dark
        bool awake, showBadge, startup, quitting, showFocus;
        long lastTick;
        int hover = -1, pressed = -1, focus = -1;
        IntPtr hOn, hOff;
        bool hotkey; // whether the global toggle shortcut is registered

        // Global shortcut that toggles Awake from anywhere, even while the window is hidden.
        const int HotkeyId = 1;
        const string HotkeyText = "Ctrl+Alt+D";

        public bool Awake { get { return awake; } }

        public MainForm() : base("Dexy", 332, CompactHeight)
        {
            labelFont = new Font(PickFont("Segoe UI Variable Text", "Segoe UI"), 13f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            titleFont = new Font(labelFont.FontFamily, 33f * s, FontStyle.Bold, GraphicsUnit.Pixel);
            rows = new[] { R(12, 8, 308, 128), R(12, 190, 308, 40), R(12, 230, 308, 40), R(184, 143, 136, 36) };
            switches = new[] { rows[IdMain], R(272, 200, 36, 20), R(272, 240, 36, 20) };

            badge = new AwakeBadge(s);
            VisibleChanged += delegate { UpdateEyeVisibility(); };
            showBadge = Settings.Get("Badge", 1) == 1;
            themeMode = Math.Max(0, Math.Min(2, Settings.Get("Theme", 2)));
            awake = Settings.Get("Awake", 0) == 1;
            try { Startup.Repair(Application.ExecutablePath); } catch { }
            startup = Startup.IsEnabled();
            SnapSwitches();

            anim.Interval = 10;
            anim.Tick += delegate { AdvanceSwitches(); };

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

            if (!IsHandleCreated) CreateHandle(); // now, so commands and the hotkey work while hidden in the tray
            miAwake.Text = hotkey ? "Awake\t" + HotkeyText : "Awake";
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
                SetShowFocus(false);
                SnapSwitches();
                Show();
            }
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        public void SetAwake(bool on)
        {
            if (awake != on && eye != null) eye.Reset(MotionEnabled, on);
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
            if (id == IdPrefs)
            {
                expanded = !expanded;
                ClientSize = new Size(ClientSize.Width, Px(expanded ? ExpandedHeight : CompactHeight));
                if (expanded)
                {
                    Rectangle area = Screen.FromControl(this).WorkingArea;
                    if (Bottom > area.Bottom) Top = Math.Max(area.Top, area.Bottom - Height);
                }
                Invalidate();
            }
            else if (id == IdMain) SetAwake(!awake);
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
            var colors = Palette.For(dark);
            if (dark) colors.Bg = Color.FromArgb(23, 25, 27);
            colors.Accent = dark ? Color.FromArgb(103, 222, 196) : Color.FromArgb(0, 112, 97);

            SetPalette(colors);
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

        bool MotionEnabled { get { return Visible && SystemInformation.IsMenuAnimationEnabled; } }

        void UpdateEyeVisibility()
        {
            anim.Stop();
            SnapSwitches();
            ReleaseEye();
            if (!Visible || quitting) return;
            try
            {
                eye = new LivingEye(this, s, OnEyeFrame,
                    () => PointToScreen(new Point(Px(256), Px(72))));
                eye.Reset(MotionEnabled, awake);
            }
            catch (ExternalException ex) { UseBasicEye(ex); }
            catch (DllNotFoundException ex) { UseBasicEye(ex); }
        }

        void ReleaseEye()
        {
            if (eye == null) return;
            eye.Dispose();
            eye = null;
        }

        void UseBasicEye(Exception ex)
        {
            Debug.WriteLine(ex);
            ReleaseEye();
            if (switching) anim.Start();
        }

        void OnEyeFrame()
        {
            if (switching) AdvanceSwitches();
            else Invalidate(Rectangle.Ceiling(rows[IdMain]));
        }

        void SnapSwitches()
        {
            switching = false;
            for (int i = 0; i < SwitchCount; i++) shown[i] = IsOn(i) ? 1 : 0;
        }

        void Animate()
        {
            if (!Visible) { SnapSwitches(); return; }
            lastTick = Stopwatch.GetTimestamp();
            switching = true;
            // The eye and switches share the compositor clock when available.
            if (eye != null && eye.Animating) eye.Wake();
            else anim.Start();
        }

        void AdvanceSwitches()
        {
            long now = Stopwatch.GetTimestamp();
            float elapsed = (now - lastTick) / (float)Stopwatch.Frequency;
            lastTick = now;
            bool done = true;
            for (int i = 0; i < SwitchCount; i++)
            {
                float step = elapsed / (i == IdMain ? 0.32f : 0.2f);
                float target = IsOn(i) ? 1 : 0;
                shown[i] = shown[i] < target ? Math.Min(target, shown[i] + step) : Math.Max(target, shown[i] - step);
                done &= shown[i] == target;
            }
            if (done) { switching = false; anim.Stop(); }
            Invalidate();
        }

        static float Ease(float t) { return t * t * (3 - 2 * t); }

        // ---- painting ----

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;

            DrawMainSwitch(g);
            DrawFooter(g);
            if (expanded) DrawPreferences(g);

            if (showFocus && focus >= 0 && ContainsFocus)
            {
                RectangleF fr = rows[focus];
                if (focus == IdMain) fr.Inflate(4 * s, 4 * s);
                using (var pen = new Pen(pal.Text, 1.5f * s))
                using (var path = Art.RoundRect(fr, focus == IdMain ? fr.Height / 2 : 8 * s))
                    g.DrawPath(pen, path);
            }
        }

        void DrawMainSwitch(Graphics g)
        {
            float t = Ease(shown[IdMain]);
            Color idle = pal.Dark ? Color.FromArgb(46, 49, 53) : Color.FromArgb(225, 228, 231);
            Color track = Palette.Lerp(idle, pal.Accent, t);
            if (hover == IdMain) track = Palette.Lerp(track, pal.Text, pressed == IdMain ? 0.14f : 0.06f);
            using (var path = Art.RoundRect(rows[IdMain], 64 * s))
            using (var brush = new SolidBrush(track))
            using (var pen = new Pen(Palette.Lerp(track, pal.Text, 0.16f), s))
            {
                g.FillPath(brush, path);
                g.DrawPath(pen, path);
            }

            // Fade the caption out as the eye crosses it, then reveal it on the other side.
            bool right = t >= 0.5f;
            int x = right ? 23 : 119;
            Color ink = right ? pal.Bg : pal.Text;
            float opacity = Math.Abs(2 * t - 1);
            Label(g, right ? "Awake" : "Idle", titleFont, R(x, 37, 190, 44),
                Palette.Lerp(track, ink, opacity), track, true);
            Label(g, right ? "Sleep prevented" : "Sleep allowed", labelFont, R(x, 82, 190, 22),
                Palette.Lerp(track, ink, opacity * 0.82f), track, true);

            float cx = 76 + 180 * t;
            float radius = pressed == IdMain && hover == IdMain ? 51 : 54;
            using (var shadow = new SolidBrush(Color.FromArgb(40, Color.Black)))
                g.FillEllipse(shadow, R(cx - radius, 75 - radius, radius * 2, radius * 2));
            RectangleF bounds = R(cx - radius, 72 - radius, radius * 2, radius * 2);
            if (eye != null)
            {
                try { eye.Draw(g, bounds, t); return; }
                catch (ExternalException ex) { UseBasicEye(ex); }
            }
            using (var brush = new SolidBrush(pal.Bg)) g.FillEllipse(brush, bounds);
            Art.DrawEye(g, R(cx - 28, 55, 56, 34), t, pal.Text, pal.Accent, pal.Bg, 3 * s);
        }

        void DrawFooter(Graphics g)
        {
            using (var pen = new Pen(Palette.Lerp(pal.Bg, pal.Text, 0.22f), s))
            using (var key = Art.RoundRect(R(23, 150, 52, 22), 5 * s))
                g.DrawPath(pen, key);
            Label(g, "Space", labelFont, R(23, 150, 52, 22), pal.Muted, pal.Bg, true);
            Label(g, "to toggle", labelFont, R(82, 143, 90, 36), pal.Muted, pal.Bg);
            Color ink = hover == IdPrefs || expanded ? pal.Text : pal.KnobOff;
            Label(g, "Preferences", labelFont, R(194, 143, 92, 36), ink, pal.Bg, true);
            int dy = expanded ? -2 : 2;
            using (var pen = new Pen(ink, 1.6f * s))
                g.DrawLines(pen, new[] { new PointF(291 * s, (161 - dy) * s), new PointF(296 * s, (161 + dy) * s),
                                         new PointF(301 * s, (161 - dy) * s) });
        }

        void DrawPreferences(Graphics g)
        {
            using (var line = new Pen(pal.Divider, s)) g.DrawLine(line, 24 * s, 184 * s, 308 * s, 184 * s);
            using (var pen = new Pen(pal.Muted, 1.4f * s))
            {
                using (var path = Art.RoundRect(R(24, 203, 16, 11), 2 * s)) g.DrawPath(pen, path);
                using (var dot = new SolidBrush(pal.Muted)) g.FillEllipse(dot, R(30.5f, 205, 3, 3));
                g.DrawLine(pen, 32 * s, 214 * s, 32 * s, 217 * s);
                g.DrawLine(pen, 28 * s, 217 * s, 36 * s, 217 * s);
                for (int i = 0; i < 4; i++)
                    g.DrawRectangle(pen, (25 + 8 * (i % 2)) * s, (243 + 8 * (i / 2)) * s, 5.5f * s, 5.5f * s);
            }
            Label(g, "Show awake dot", labelFont, R(54, 190, 208, 40), pal.Text, pal.Bg);
            Label(g, "Start with Windows", labelFont, R(54, 230, 208, 40), pal.Text, pal.Bg);
            for (int i = IdBadge; i <= IdStart; i++)
            {
                RectangleF r = switches[i];
                float t = Ease(shown[i]);
                Color off = hover == i ? pal.TrackHover : pal.Track;
                Color on = hover == i ? pal.Text : pal.KnobOff;
                using (var path = Art.RoundRect(r, r.Height / 2))
                using (var brush = new SolidBrush(Palette.Lerp(off, on, t)))
                    g.FillPath(brush, path);
                using (var knob = new SolidBrush(Palette.Lerp(pal.KnobOff, pal.Bg, t)))
                    g.FillEllipse(knob, r.X + (3 + 16 * t) * s, r.Y + 3 * s, 14 * s, 14 * s);
            }
        }

        static void Label(Graphics g, string text, Font font, RectangleF bounds, Color color, Color background, bool center = false)
        {
            TextRenderer.DrawText(g, text, font, Rectangle.Round(bounds), color, background,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine |
                (center ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left));
        }

        // ---- input ----

        int Hit(Point p)
        {
            if (rows[IdPrefs].Contains(p)) return IdPrefs;
            if (rows[IdMain].Contains(p)) return IdMain;
            if (expanded && rows[IdBadge].Contains(p)) return IdBadge;
            if (expanded && rows[IdStart].Contains(p)) return IdStart;
            return -1;
        }

        void MoveFocus(bool reverse)
        {
            int count = expanded ? TabOrder.Length : 2;
            int i = showFocus ? Array.IndexOf(TabOrder, focus) : -1;
            if (reverse && i < 0) i = 0;
            focus = TabOrder[(i + (reverse ? count - 1 : 1)) % count];
            showFocus = true;
            Invalidate();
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
            focus = -1;
            Invalidate();
            SetShowFocus(false);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            int h = Hit(e.Location);
            if (h >= 0 && h == pressed) Press(h);
            pressed = -1;
            Invalidate();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Tab:
                    MoveFocus(false); return true;
                case Keys.Shift | Keys.Tab:
                    MoveFocus(true); return true;
                case Keys.Space:
                case Keys.Enter:
                    Press(showFocus && focus >= 0 ? focus : IdMain); return true;
                case Keys.Escape:
                    Hide(); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ---- global hotkey ----

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Fails quietly if another app already owns the combination.
            hotkey = Native.RegisterHotKey(Handle, HotkeyId,
                Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, (uint)Keys.D);
            if (miAwake != null) miAwake.Text = hotkey ? "Awake\t" + HotkeyText : "Awake";
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (hotkey) Native.UnregisterHotKey(Handle, HotkeyId);
            hotkey = false;
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY && (int)m.WParam == HotkeyId)
            {
                SetAwake(!awake);
                return;
            }
            base.WndProc(ref m);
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
            ReleaseEye();
            titleFont.Dispose();
            labelFont.Dispose();
            anim.Dispose();
            DestroyIcons(hOn, hOff);
            hOn = hOff = IntPtr.Zero;
            Application.ExitThread(); // also covers sign-out / shutdown
        }
    }
}
