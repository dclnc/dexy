// DexySetup.exe: per-user installer. The installed copy (Uninstall.exe) is the uninstaller.
//   DexySetup.exe [/S] [/launch]     install (silent with /S)
//   Uninstall.exe [/S]               uninstall (also: DexySetup.exe /uninstall [/S])
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Dexy Setup")]
[assembly: AssemblyProduct("Dexy")]
[assembly: AssemblyDescription("Installs or removes Dexy.")]
[assembly: AssemblyCompany("Dexy")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace Dexy
{
    static class Paths
    {
        static readonly string Programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        public static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Dexy");
        public static readonly string App = Path.Combine(Dir, "Dexy.exe");
        public static readonly string Uninstaller = Path.Combine(Dir, "Uninstall.exe");
        public static readonly string Shortcut = Path.Combine(Programs, "Dexy.lnk");
        public static readonly string LegacyMenuFolder = Path.Combine(Programs, "Dexy");
        public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Dexy";

        // Places older or stray copies may have left files.
        public static readonly string[] Legacy =
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Dexy"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dexy"),
        };

        public static string Self { get { return Path.GetFullPath(Assembly.GetExecutingAssembly().Location); } }
    }

    static class Installer
    {
        public const string Version = "1.0.0";

        public static void Install()
        {
            StopApp();
            string self = Paths.Self;
            Directory.CreateDirectory(Paths.Dir);

            // Clear anything an older version left behind.
            foreach (var f in Directory.GetFiles(Paths.Dir))
                if (!Same(f, self)) Retry(delegate { DeleteFile(f); });
            foreach (var d in Directory.GetDirectories(Paths.Dir))
                Retry(delegate { DeleteTree(d); });

            Retry(delegate
            {
                using (var rs = Assembly.GetExecutingAssembly().GetManifestResourceStream("Dexy.exe"))
                using (var fs = File.Create(Paths.App))
                    rs.CopyTo(fs);
            });
            if (!Same(self, Paths.Uninstaller))
                Retry(delegate { File.Copy(self, Paths.Uninstaller, true); });

            TryDeleteTree(Paths.LegacyMenuFolder);
            Shell.CreateShortcut(Paths.Shortcut, Paths.App, Paths.Dir, "Dexy");

            using (var k = Registry.CurrentUser.CreateSubKey(Paths.UninstallKey))
            {
                k.SetValue("DisplayName", "Dexy");
                k.SetValue("DisplayVersion", Version);
                k.SetValue("Publisher", "Dexy");
                k.SetValue("DisplayIcon", Paths.App + ",0");
                k.SetValue("InstallLocation", Paths.Dir);
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                k.SetValue("UninstallString", "\"" + Paths.Uninstaller + "\"");
                k.SetValue("QuietUninstallString", "\"" + Paths.Uninstaller + "\" /S");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)(DirSize(Paths.Dir) / 1024), RegistryValueKind.DWord);
            }

            // Keep "Start with Windows" pointing at the freshly installed exe.
            Startup.Retarget(Paths.App);
        }

        public static void Uninstall()
        {
            StopApp();
            try { Startup.Disable(); } catch { }
            TryDeleteFile(Paths.Shortcut);
            TryDeleteTree(Paths.LegacyMenuFolder);
            try { Registry.CurrentUser.DeleteSubKeyTree(Settings.Key, false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(Paths.UninstallKey, false); } catch { }
            Retry(delegate { if (Directory.Exists(Paths.Dir)) DeleteTree(Paths.Dir); });
            foreach (var d in Paths.Legacy) TryDeleteTree(d);
            try
            {
                foreach (var f in Directory.GetFiles(Path.GetTempPath(), "Dexy-Uninstall-*.exe"))
                    if (!Same(f, Paths.Self)) TryDeleteFile(f);
            }
            catch { }
        }

        // Ask the running app to quit cleanly (removes its tray icon); force it only if it's ours and stuck.
        static void StopApp()
        {
            bool asked = Ipc.Signal(Ipc.Quit);
            int deadline = Environment.TickCount + (asked ? 4000 : 0);
            foreach (var p in Process.GetProcessesByName("Dexy"))
            {
                using (p)
                {
                    try
                    {
                        string path = null;
                        try { path = p.MainModule.FileName; } catch { }
                        if (p.WaitForExit(Math.Max(0, deadline - Environment.TickCount))) continue;
                        if (path == null || IsUnder(path, Paths.Dir)) { p.Kill(); p.WaitForExit(3000); }
                    }
                    catch { }
                }
            }
        }

        // A running exe can't delete itself: a hidden cmd removes the temp uninstaller once it exits.
        public static void ScheduleSelfDelete(string self)
        {
            try
            {
                var psi = new ProcessStartInfo("cmd.exe", "/d /c ping 127.0.0.1 -n 3 >nul & del /f /q \"" + self + "\"");
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.WorkingDirectory = Path.GetTempPath();
                Process.Start(psi);
            }
            catch { }
        }

        public static bool IsUnder(string path, string dir)
        {
            string p = Path.GetFullPath(path).TrimEnd('\\') + "\\";
            string d = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
            return p.StartsWith(d, StringComparison.OrdinalIgnoreCase);
        }

        static bool Same(string a, string b)
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }

        static void Retry(Action action)
        {
            for (int i = 0; ; i++)
            {
                try { action(); return; }
                catch (Exception)
                {
                    if (i >= 30) throw;
                    Thread.Sleep(120);
                }
            }
        }

        static void DeleteFile(string f)
        {
            if (!File.Exists(f)) return;
            File.SetAttributes(f, FileAttributes.Normal);
            File.Delete(f);
        }

        static void DeleteTree(string dir)
        {
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(dir, true);
        }

        static void TryDeleteFile(string f) { try { DeleteFile(f); } catch { } }
        static void TryDeleteTree(string d) { try { DeleteTree(d); } catch { } }

        static long DirSize(string dir)
        {
            long n = 0;
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) n += new FileInfo(f).Length;
            return n;
        }
    }

    static class Shell
    {
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class CShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int cch, IntPtr fd, uint flags);
            void GetIDList(out IntPtr pidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int cch);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int cch);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int cch);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short hotkey);
            void SetHotkey(short hotkey);
            void GetShowCmd(out int cmd);
            void SetShowCmd(int cmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int cch, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
            void Resolve(IntPtr hwnd, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }

        public static void CreateShortcut(string lnk, string target, string workDir, string description)
        {
            var link = (IShellLinkW)new CShellLink();
            try
            {
                link.SetPath(target);
                link.SetWorkingDirectory(workDir);
                link.SetDescription(description);
                link.SetIconLocation(target, 0);
                Directory.CreateDirectory(Path.GetDirectoryName(lnk));
                ((IPersistFile)link).Save(lnk, true);
            }
            finally { Marshal.ReleaseComObject(link); }
        }
    }

    sealed class SetupForm : Form
    {
        enum St { Ready, Busy, Done, Failed }

        readonly bool uninstall;
        readonly float s;
        readonly Palette pal;
        readonly Font titleFont, buttonFont, smallFont;
        readonly RectangleF rIcon, rButton;
        St state = St.Ready;
        bool hot, down;
        string error;
        public int ExitCode = 1;

        public SetupForm(bool uninstall)
        {
            this.uninstall = uninstall;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) s = g.DpiX / 96f;
            pal = Palette.For(ThemeInfo.AppsDark());

            Text = uninstall ? "Uninstall Dexy" : "Dexy Setup";
            Icon = Art.LoadAppIcon() ?? Icon;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = pal.Bg;
            ClientSize = new Size(Px(340), Px(300));
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);

            string family = "Segoe UI";
            using (var f = new Font("Segoe UI Variable Display", 10f)) if (f.Name == "Segoe UI Variable Display") family = f.Name;
            titleFont = new Font(family, 24f * s, FontStyle.Bold, GraphicsUnit.Pixel);
            buttonFont = new Font(family, 14f * s, FontStyle.Bold, GraphicsUnit.Pixel);
            smallFont = new Font(family, 12f * s, FontStyle.Regular, GraphicsUnit.Pixel);

            rIcon = R(130, 40, 80, 80);
            rButton = R(90, 212, 160, 44);
        }

        int Px(float v) { return (int)Math.Round(v * s); }
        RectangleF R(float x, float y, float w, float h) { return new RectangleF(x * s, y * s, w * s, h * s); }

        string ButtonText
        {
            get
            {
                switch (state)
                {
                    case St.Ready: return uninstall ? "Uninstall" : "Install";
                    case St.Busy: return "···";
                    case St.Done: return uninstall ? "Close" : "Open";
                    default: return "Close";
                }
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ThemeInfo.ApplyTitleBar(Handle, pal);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(pal.Bg);

            GraphicsState gs = g.Save();
            g.TranslateTransform(rIcon.X, rIcon.Y);
            Art.DrawAppIcon(g, rIcon.Width);
            g.Restore(gs);

            if (state == St.Done)
            {
                float d = 30 * s;
                var b = new RectangleF(rIcon.Right - d * 0.7f, rIcon.Bottom - d * 0.7f, d, d);
                using (var br = new SolidBrush(pal.Bg)) g.FillEllipse(br, RectangleF.Inflate(b, 3 * s, 3 * s));
                using (var br = new SolidBrush(pal.Success)) g.FillEllipse(br, b);
                using (var pen = new Pen(Color.White, 2.6f * s))
                {
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    g.DrawLines(pen, new[]
                    {
                        new PointF(b.X + d * 0.28f, b.Y + d * 0.52f),
                        new PointF(b.X + d * 0.44f, b.Y + d * 0.67f),
                        new PointF(b.X + d * 0.72f, b.Y + d * 0.36f),
                    });
                }
            }

            const TextFormatFlags center = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                                           TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(g, "Dexy", titleFont, new Rectangle(0, Px(134), ClientSize.Width, Px(34)), pal.Text, pal.Bg, center);
            string sub = state == St.Failed ? error : "v" + Installer.Version;
            TextRenderer.DrawText(g, sub, smallFont, new Rectangle(Px(16), Px(170), ClientSize.Width - Px(32), Px(22)),
                state == St.Failed ? pal.Danger : pal.Muted, pal.Bg, center);

            Color bc = state == St.Busy ? pal.Track : (hot ? pal.AccentHover : pal.Accent);
            RectangleF br2 = rButton;
            if (down && hot) br2.Inflate(-1.5f * s, -1.5f * s);
            using (var p = Art.RoundRect(br2, br2.Height / 2))
            using (var b = new SolidBrush(bc))
                g.FillPath(b, p);
            TextRenderer.DrawText(g, ButtonText, buttonFont, Rectangle.Round(rButton),
                state == St.Busy ? pal.Muted : Color.White, bc, center);
        }

        void Act()
        {
            switch (state)
            {
                case St.Ready:
                    state = St.Busy;
                    Invalidate();
                    var t = new Thread(delegate ()
                    {
                        string err = null;
                        try { if (uninstall) Installer.Uninstall(); else Installer.Install(); }
                        catch (Exception ex) { err = ex.Message; }
                        BeginInvoke((MethodInvoker)delegate
                        {
                            error = err;
                            state = err == null ? St.Done : St.Failed;
                            ExitCode = err == null ? 0 : 1;
                            Invalidate();
                        });
                    });
                    t.IsBackground = true;
                    t.SetApartmentState(ApartmentState.STA); // shell link creation is COM
                    t.Start();
                    break;
                case St.Done:
                    if (!uninstall) { try { Process.Start(Paths.App); } catch { } }
                    Close();
                    break;
                case St.Failed:
                    Close();
                    break;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool h = rButton.Contains(e.Location) && state != St.Busy;
            if (h == hot) return;
            hot = h;
            Cursor = h ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hot) { hot = false; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            // Test the position, not hover: touch and pen can press without a hover first.
            if (e.Button == MouseButtons.Left && state != St.Busy && rButton.Contains(e.Location)) { down = true; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            bool wasDown = down;
            down = false;
            Invalidate();
            if (wasDown && rButton.Contains(e.Location)) Act();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Enter || keyData == Keys.Space) { if (state != St.Busy) Act(); return true; }
            if (keyData == Keys.Escape) { Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (state == St.Busy && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; return; }
            if (state == St.Ready) ExitCode = 0; // cancelled is not a failure
            base.OnFormClosing(e);
        }
    }

    static class SetupProgram
    {
        [STAThread]
        static int Main(string[] args)
        {
            bool silent = false, uninstall = false, stage2 = false, launch = false;
            int parent = 0;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].ToLowerInvariant();
                if (a == "/s" || a == "-s" || a == "/silent" || a == "/quiet") silent = true;
                else if (a == "/uninstall" || a == "-uninstall") uninstall = true;
                else if (a == "/launch") launch = true;
                else if (a == "/stage2") stage2 = true;
                else if (a == "/parent" && i + 1 < args.Length) int.TryParse(args[++i], out parent);
            }
            string self = Paths.Self;
            if (Path.GetFileName(self).StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase)) uninstall = true;

            // The uninstaller lives inside the folder it deletes, so it hands off to a temp copy.
            if (uninstall && !stage2 && Installer.IsUnder(self, Paths.Dir))
            {
                string tmp = Path.Combine(Path.GetTempPath(), "Dexy-Uninstall-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".exe");
                File.Copy(self, tmp, true);
                var psi = new ProcessStartInfo(tmp, "/uninstall /stage2 /parent " + Process.GetCurrentProcess().Id + (silent ? " /S" : ""));
                psi.UseShellExecute = false;
                psi.WorkingDirectory = Path.GetTempPath();
                Process.Start(psi);
                return 0;
            }

            if (stage2 && parent > 0)
            {
                try { using (var p = Process.GetProcessById(parent)) p.WaitForExit(10000); } catch { }
            }

            int code = 0;
            try
            {
                if (silent)
                {
                    try
                    {
                        if (uninstall) Installer.Uninstall();
                        else
                        {
                            Installer.Install();
                            if (launch) Process.Start(Paths.App);
                        }
                    }
                    catch { code = 1; }
                }
                else
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    var form = new SetupForm(uninstall);
                    Application.Run(form);
                    code = form.ExitCode;
                }
            }
            finally
            {
                if (stage2) Installer.ScheduleSelfDelete(self);
            }
            return code;
        }
    }
}
