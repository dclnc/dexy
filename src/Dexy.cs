// Dexy: keeps the system, and unless told otherwise the display, awake while switched on.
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
        // With screenOff, Windows still turns the display off after its own idle time.
        public static void Apply(bool on, bool screenOff)
        {
            uint keep = screenOff ? SystemRequired : SystemRequired | DisplayRequired;
            Native.SetThreadExecutionState(on ? Continuous | keep : Continuous);
        }
    }

    // A small steady dot at the top of the screen while Dexy is on. Clicks pass through it.
    sealed class AwakeBadge : Form
    {
        readonly float scale;

        public AwakeBadge(float scale)
        {
            this.scale = scale;
            Text = "Dexy - Awake";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(Px(20), Px(20));
        }

        int Px(int n) { return (int)Math.Round(n * scale); }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                // Layered + transparent passes clicks through, including to other processes.
                // Topmost is set here because the TopMost property would make Show() take the focus.
                cp.ExStyle |= 0x80000 | 0x20 | 0x08000000 | 0x80 | 0x8; // layered, transparent, no activate, tool window, topmost
                return cp;
            }
        }

        public void UpdateVisibility(bool show)
        {
            if (!show) { Hide(); return; }
            // The taskbar can rise above even a topmost window.
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + Px(2));
            if (!Visible) Show();
            PaintDot();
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
            IntPtr image;
            using (var bmp = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                using (var rim = new SolidBrush(Palette.Bg)) // keeps the dot visible on a bright desktop
                using (var dot = new SolidBrush(Palette.Accent))
                {
                    Art.Smooth(g);
                    g.FillEllipse(rim, 4 * scale, 4 * scale, 12 * scale, 12 * scale);
                    g.FillEllipse(dot, 6 * scale, 6 * scale, 8 * scale, 8 * scale);
                }
                image = bmp.GetHbitmap(Color.FromArgb(0));
            }
            IntPtr dc = CreateCompatibleDC(IntPtr.Zero), old = SelectObject(dc, image);
            try
            {
                Size size = Size;
                Point origin = Point.Empty;
                int blend = 0x01FF0000; // AC_SRC_OVER, full opacity, AC_SRC_ALPHA
                if (!UpdateLayeredWindow(Handle, IntPtr.Zero, IntPtr.Zero, ref size, dc, ref origin, 0, ref blend, 2))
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

    // A settings row: label on the left, app-style switch on the right. The whole row is clickable.
    // It is a real CheckBox, so keyboard, focus and screen readers work as usual.
    sealed class SwitchRow : CheckBox
    {
        readonly float s;
        readonly System.Windows.Forms.Timer anim = new System.Windows.Forms.Timer { Interval = 10 };
        readonly Stopwatch clock = new Stopwatch();
        float shown; // the knob's position, 0 off to 1 on
        bool hover;

        public SwitchRow(string text, Font font, Rectangle bounds, float scale, Action toggle)
        {
            s = scale;
            Text = text;
            Font = font;
            Bounds = bounds;
            AutoCheck = false; // the form decides, then sets Checked
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Click += delegate { toggle(); };
            anim.Tick += delegate { Step(); };
        }

        protected override void OnCheckedChanged(EventArgs e)
        {
            base.OnCheckedChanged(e);
            if (Visible && SystemInformation.IsMenuAnimationEnabled) { clock.Restart(); anim.Start(); }
            else { anim.Stop(); shown = Checked ? 1 : 0; Invalidate(); }
        }

        void Step()
        {
            float target = Checked ? 1 : 0, step = clock.ElapsedMilliseconds / 120f;
            clock.Restart();
            shown = shown < target ? Math.Min(target, shown + step) : Math.Max(target, shown - step);
            if (shown == target) anim.Stop();
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; base.OnMouseLeave(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Art.Smooth(g);
            g.Clear(Palette.Bg);
            Color back = hover ? Palette.Raised : Palette.Bg;
            if (hover)
                using (var path = Art.RoundRect(ClientRectangle, 8 * s))
                using (var brush = new SolidBrush(back)) g.FillPath(brush, path);

            float pad = 12 * s, w = 36 * s, h = 20 * s;
            TextRenderer.DrawText(g, Text, Font, Rectangle.Round(new RectangleF(pad, 0, Width - 3 * pad - w, Height)), Palette.Text, back,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);

            var r = new RectangleF(Width - pad - w, (Height - h) / 2, w, h);
            using (var path = Art.RoundRect(r, h / 2))
            using (var brush = new SolidBrush(Palette.Lerp(Palette.Track, Palette.Accent, shown))) g.FillPath(brush, path);
            using (var knob = new SolidBrush(Palette.Lerp(Palette.Text, Palette.OnAccent, shown)))
                g.FillEllipse(knob, r.X + (3 + 16 * shown) * s, r.Y + 3 * s, 14 * s, 14 * s);

            if (Focused && ShowFocusCues)
                using (var path = Art.RoundRect(new RectangleF(s, s, Width - 2 * s, Height - 2 * s), 8 * s))
                using (var pen = new Pen(Palette.Accent, 2 * s)) g.DrawPath(pen, path);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) anim.Dispose();
            base.Dispose(disposing);
        }
    }

    sealed class MainForm : PanelForm
    {
        readonly Font labelFont, titleFont;
        readonly AwakeBadge badge;
        readonly SwitchRow awakeRow, screenRow, badgeRow, startupRow;
        readonly MenuItem miAwake;
        readonly NotifyIcon tray = new NotifyIcon();
        readonly List<EventWaitHandle> events = new List<EventWaitHandle>();
        bool awake, screenOff, showBadge, quitting;
        IntPtr hOn, hOff;
        bool hotkey; // whether the global toggle shortcut is registered

        // Global shortcut that toggles Dexy from anywhere, even while the window is hidden.
        const int HotkeyId = 1;
        const string HotkeyText = "Ctrl+Alt+D";

        public bool Awake { get { return awake; } }

        public MainForm() : base("Dexy", 340, 241)
        {
            labelFont = new Font(PickFont("Segoe UI Variable Text", "Segoe UI"), 13f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            titleFont = new Font(PickFont("Segoe UI Variable Text Semibold", "Segoe UI Semibold"), 18f * s, FontStyle.Regular, GraphicsUnit.Pixel);
            awakeRow = Row("Keep awake", titleFont, 12, () => SetAwake(!awake));
            screenRow = Row("Let the screen turn off", labelFont, 84, () => SetScreenOff(!screenOff));
            badgeRow = Row("Show dot while on", labelFont, 133, () => SetBadge(!showBadge));
            startupRow = Row("Start with Windows", labelFont, 182, () => SetStartup(!startupRow.Checked));

            badge = new AwakeBadge(s);
            showBadge = Settings.Get("Badge", 1) == 1;
            screenOff = Settings.Get("ScreenOff", 0) == 1;
            awake = Settings.Get("Awake", 0) == 1;
            try { Startup.Repair(Application.ExecutablePath); } catch { }
            awakeRow.Checked = awake;
            screenRow.Checked = screenOff;
            badgeRow.Checked = showBadge;
            startupRow.Checked = Startup.IsEnabled();

            var menu = new ContextMenu();
            miAwake = new MenuItem("Keep awake", delegate { SetAwake(!awake); });
            miAwake.Checked = awake;
            menu.MenuItems.Add(miAwake);
            menu.MenuItems.Add("-");
            menu.MenuItems.Add(new MenuItem("Open Dexy", delegate { ShowMain(); }));
            menu.MenuItems.Add(new MenuItem("Quit", delegate { Quit(); }));
            tray.ContextMenu = menu;
            tray.MouseClick += (o, e) => { if (e.Button == MouseButtons.Left) ShowMain(); };

            Native.DarkMenus();
            BuildTrayIcons();
            Power.Apply(awake, screenOff);
            tray.Visible = true;
            UpdateBadge();

            if (!IsHandleCreated) CreateHandle(); // now, so commands and the hotkey work while hidden in the tray
            NameShortcut();
            Listen(Ipc.Show, ShowMain);
            Listen(Ipc.On, () => SetAwake(true));
            Listen(Ipc.Off, () => SetAwake(false));
            Listen(Ipc.Toggle, () => SetAwake(!awake));
            Listen(Ipc.Quit, Quit);
            SystemEvents.UserPreferenceChanged += OnPrefChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        }

        SwitchRow Row(string text, Font font, int y, Action toggle)
        {
            var row = new SwitchRow(text, font, Rectangle.Round(R(12, y, 316, 47)), s, toggle);
            Controls.Add(row);
            return row;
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

        public void ShowMain()
        {
            if (!Visible) { ActiveControl = awakeRow; Show(); }
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        public void SetAwake(bool on)
        {
            awake = on;
            Power.Apply(on, screenOff);
            UpdateBadge();
            Settings.Set("Awake", on ? 1 : 0);
            miAwake.Checked = awakeRow.Checked = on;
            UpdateTray();
        }

        void SetScreenOff(bool on)
        {
            screenRow.Checked = screenOff = on;
            Settings.Set("ScreenOff", on ? 1 : 0);
            Power.Apply(awake, on);
        }

        void SetBadge(bool on)
        {
            badgeRow.Checked = showBadge = on;
            Settings.Set("Badge", on ? 1 : 0);
            UpdateBadge();
        }

        void SetStartup(bool on)
        {
            try
            {
                if (on) Startup.Enable(Application.ExecutablePath);
                else Startup.Disable();
            }
            catch { }
            startupRow.Checked = Startup.IsEnabled();
        }

        void UpdateBadge() { badge.UpdateVisibility(!quitting && awake && showBadge); }

        void OnDisplayChanged(object sender, EventArgs e) { Post(UpdateBadge); }

        public void Quit()
        {
            if (quitting) return;
            quitting = true;
            UpdateBadge();
            Power.Apply(false, screenOff); // keeps the saved preference; only releases the request
            tray.Visible = false;
            Application.Exit();
        }

        // ---- tray ----

        void OnPrefChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.Desktop) Post(UpdateBadge); // the taskbar may have moved
            if (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.Color ||
                e.Category == UserPreferenceCategory.VisualStyle) Post(BuildTrayIcons); // the taskbar may have changed colour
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
            tray.Text = awake ? "Dexy is on" : "Dexy is off";
        }

        // ---- painting and keys ----

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var line = new Pen(Palette.Line, s))
                foreach (float at in new[] { 131.5f, 180.5f })
                {
                    float y = (float)Math.Round(at * s);
                    e.Graphics.DrawLine(line, 24 * s, y, 316 * s, y);
                }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Hide(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ---- global hotkey ----

        void NameShortcut() { miAwake.Text = hotkey ? "Keep awake\t" + HotkeyText : "Keep awake"; }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Fails quietly if another app already owns the combination.
            hotkey = Native.RegisterHotKey(Handle, HotkeyId,
                Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, (uint)Keys.D);
            if (miAwake != null) NameShortcut();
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
            startupRow.Checked = Startup.IsEnabled(); // may have been changed in Task Manager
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
            DestroyIcons(hOn, hOff);
            hOn = hOff = IntPtr.Zero;
            Application.ExitThread(); // also covers sign-out / shutdown
        }
    }
}
