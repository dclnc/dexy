// Shared between Dexy.exe and DexySetup.exe.
using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyProduct("Dexy")]
[assembly: AssemblyCompany("Dexy")]
[assembly: AssemblyVersion(Dexy.Product.Version + ".0")]
[assembly: AssemblyFileVersion(Dexy.Product.Version + ".0")]

namespace Dexy
{
    static class Product
    {
        // The release version: the workflow checks release tags against it.
        public const string Version = "1.2.1";
    }

    // Named kernel objects used for single-instance and for commands sent to the running app.
    static class Ipc
    {
        const string P = @"Local\Dexy-6f1c2a.";
        public const string Instance = P + "Instance";
        public const string Show = P + "Show";
        public const string On = P + "On";
        public const string Off = P + "Off";
        public const string Toggle = P + "Toggle";
        public const string Quit = P + "Quit";

        public static bool Signal(string name)
        {
            try
            {
                using (var ev = EventWaitHandle.OpenExisting(name)) return ev.Set();
            }
            catch { return false; }
        }
    }

    static class Native
    {
        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr handle);

        [DllImport("user32.dll")]
        public static extern bool AllowSetForegroundWindow(int processId);

        [DllImport("kernel32.dll")]
        public static extern uint SetThreadExecutionState(uint flags);

        public const int WM_HOTKEY = 0x0312;
        public const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000;

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);

        [DllImport("user32.dll")]
        public static extern bool UnregisterHotKey(IntPtr hwnd, int id);

        // Undocumented but stable since Windows 10 1903: lets native (tray) menus follow dark mode.
        [DllImport("uxtheme.dll", EntryPoint = "#135")]
        static extern int SetPreferredAppMode(int mode);

        [DllImport("uxtheme.dll", EntryPoint = "#136")]
        static extern void FlushMenuThemes();

        public static void SetMenuTheme(bool dark)
        {
            try { SetPreferredAppMode(dark ? 2 : 3); FlushMenuThemes(); }
            catch { }
        }
    }

    sealed class Palette
    {
        public bool Dark;
        public Color Bg, Text, Muted, Track, TrackHover, Accent, AccentHover, KnobOff, Divider;

        public static Palette For(bool dark)
        {
            var p = new Palette();
            p.Dark = dark;
            p.Bg = C(dark ? 0x101010 : 0xFAFAFA);
            p.Text = C(dark ? 0xFFFFFF : 0x101010);
            p.Muted = C(dark ? 0xADADAD : 0x606060);
            p.Track = C(dark ? 0x393939 : 0xCCCCCC);
            p.TrackHover = C(dark ? 0x505050 : 0xBBBBBB);
            p.Accent = p.Text;
            p.AccentHover = C(dark ? 0xDEDEDE : 0x303030);
            p.KnobOff = C(dark ? 0xC5C5C5 : 0x555555);
            p.Divider = C(dark ? 0x303030 : 0xDDDDDD);
            return p;
        }

        static Color C(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }

        public static Color Lerp(Color a, Color b, float t)
        {
            if (t <= 0) return a;
            if (t >= 1) return b;
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }
    }

    static class ThemeInfo
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        public static bool AppsDark() { return Settings.ReadInt(Key, "AppsUseLightTheme", 1) == 0; }
        public static bool TaskbarDark() { return Settings.ReadInt(Key, "SystemUsesLightTheme", 0) == 0; }

        // Dark/light title bar, and on Windows 11 a caption painted the same colour as the window.
        public static void ApplyTitleBar(IntPtr hwnd, Palette p)
        {
            int dark = p.Dark ? 1 : 0;
            Native.DwmSetWindowAttribute(hwnd, 20, ref dark, 4);
            int caption = ColorRef(p.Bg);
            Native.DwmSetWindowAttribute(hwnd, 35, ref caption, 4);
            int text = ColorRef(p.Text);
            Native.DwmSetWindowAttribute(hwnd, 36, ref text, 4);
        }

        static int ColorRef(Color c) { return c.R | (c.G << 8) | (c.B << 16); }
    }

    static class Settings
    {
        public const string Key = @"Software\Dexy";

        public static int Get(string name, int def) { return ReadInt(Key, name, def); }

        // A DWORD under HKCU, or def if the key or value is missing or not a DWORD.
        public static int ReadInt(string key, string name, int def)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(key))
                {
                    object v = k == null ? null : k.GetValue(name);
                    return v is int ? (int)v : def;
                }
            }
            catch { return def; }
        }

        public static void Set(string name, int value)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Key))
                    k.SetValue(name, value, RegistryValueKind.DWord);
            }
            catch { }
        }
    }

    // "Start with Windows" via the per-user Run key (no admin needed).
    static class Startup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        public const string Name = "Dexy";

        static string Command(string exe) { return "\"" + exe + "\" --tray"; }

        public static string Current()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k == null ? null : k.GetValue(Name) as string;
            }
            catch { return null; }
        }

        public static bool IsEnabled()
        {
            if (string.IsNullOrEmpty(Current())) return false;
            try
            {
                // Task Manager can disable a Run entry; odd first byte = disabled.
                using (var k = Registry.CurrentUser.OpenSubKey(ApprovedKey))
                {
                    var b = k == null ? null : k.GetValue(Name) as byte[];
                    if (b != null && b.Length > 0 && (b[0] & 1) == 1) return false;
                }
            }
            catch { }
            return true;
        }

        public static void Enable(string exe)
        {
            Write(exe);
            ClearApproval();
        }

        public static void Disable()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                if (k != null) k.DeleteValue(Name, false);
            ClearApproval();
        }

        // Point an existing entry at a new exe without touching its enabled/disabled state.
        public static void Retarget(string exe)
        {
            if (!string.IsNullOrEmpty(Current())) Write(exe);
        }

        static void Write(string exe)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) k.SetValue(Name, Command(exe));
        }

        // If the entry points at an exe that no longer exists, point it at this one.
        public static void Repair(string exe)
        {
            string cmd = Current();
            if (string.IsNullOrEmpty(cmd)) return;
            string target = ExeFromCommand(cmd);
            if (target == null || !File.Exists(target)) Retarget(exe);
        }

        static string ExeFromCommand(string cmd)
        {
            cmd = cmd.Trim();
            if (cmd.StartsWith("\""))
            {
                int end = cmd.IndexOf('"', 1);
                return end > 1 ? cmd.Substring(1, end - 1) : null;
            }
            int sp = cmd.IndexOf(' ');
            return sp > 0 ? cmd.Substring(0, sp) : cmd;
        }

        static void ClearApproval()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(ApprovedKey, true))
                    if (k != null) k.DeleteValue(Name, false);
            }
            catch { }
        }
    }

    // The fixed-size, custom-painted window both apps use, scaled for the screen's DPI.
    abstract class PanelForm : Form
    {
        protected readonly float s;
        protected Palette pal;

        protected PanelForm(string title, int width, int height)
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) s = g.DpiX / 96f;
            Text = title;
            Icon = Art.LoadAppIcon() ?? Icon;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(Px(width), Px(height));
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        }

        protected int Px(float v) { return (int)Math.Round(v * s); }
        protected RectangleF R(float x, float y, float w, float h) { return new RectangleF(x * s, y * s, w * s, h * s); }

        // The first of the named font families that is installed.
        protected static string PickFont(params string[] names)
        {
            foreach (var name in names)
                using (var f = new Font(name, 10f))
                    if (f.Name == name) return name;
            return SystemFonts.MessageBoxFont.Name;
        }

        protected void SetPalette(Palette p)
        {
            pal = p;
            BackColor = p.Bg;
            if (IsHandleCreated) ThemeInfo.ApplyTitleBar(Handle, p);
            Invalidate();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (pal != null) ThemeInfo.ApplyTitleBar(Handle, pal);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Art.Smooth(e.Graphics);
            e.Graphics.Clear(pal.Bg);
            base.OnPaint(e);
        }
    }
}
