using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Dexy
{
    // Coordinates use the motion study's original 256-pixel eye space.
    sealed class LivingEye : IDisposable
    {
        readonly EyeDevice gpu;
        readonly int[][] lids = new int[51][];
        readonly Random random = new Random();
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly Action repaint;
        readonly Control owner;
        readonly Func<Point> centre;
        readonly float scale;
        readonly Thread worker;
        volatile bool stopped, visible;
        int pending, sleep;
        bool awake;
        double last, nextBlink, blinkStart = -10, lastMove, glance, transitionEnd;
        double tx, ty, gx, gy, vx, vy, blink, twitch, pupil = .394;
        Point previous;

        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        double Now { get { return clock.Elapsed.TotalSeconds; } }
        public bool Hardware { get { return gpu.Hardware; } }
        public bool Animating { get { return visible; } }

        public LivingEye(Control owner, float scale, Action repaint, Func<Point> centre)
        {
            this.owner = owner;
            this.scale = scale;
            this.repaint = repaint;
            this.centre = centre;
            using (var reader = new BinaryReader(typeof(LivingEye).Assembly.GetManifestResourceStream("Layers.bin")))
            {
                for (int i = 0; i < lids.Length; i++)
                {
                    using (var ms = new MemoryStream(reader.ReadBytes(reader.ReadInt32())))
                    using (var b = new Bitmap(ms))
                    {
                        var data = b.LockBits(new Rectangle(0,0,b.Width,b.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                        lids[i] = new int[b.Width*b.Height];
                        Marshal.Copy(data.Scan0,lids[i],0,lids[i].Length);
                        b.UnlockBits(data);
                        if (b.Width != EyeDevice.Size || b.Height != EyeDevice.Size)
                            throw new InvalidDataException("Incorrect render size.");
                    }
                }
            }
            gpu = new EyeDevice();
            worker = new Thread(Pump) { IsBackground = true };
            worker.Start();
        }

        // Keep ticking through the switch transition even if the lid is resting.
        public void Wake()
        {
            transitionEnd = Now + .42;
            Volatile.Write(ref sleep,0);
            wake.Set();
        }

        public void Reset(bool show, bool on)
        {
            if (stopped) return;
            visible = show;
            awake = on;
            last = lastMove = Now;
            nextBlink = last + 2.5 + random.NextDouble()*2;
            blinkStart = -10;
            blink = twitch = 0;
            if (!show) gx = gy = vx = vy = tx = ty = 0;
            previous = Cursor.Position;
            Wake();
        }

        // Wait for the compositor without blocking the UI. Never queue a backlog of old targets.
        void Pump()
        {
            while (!stopped)
            {
                if (!visible) { wake.WaitOne(); continue; }
                int wait = Volatile.Read(ref sleep);
                if (wait > 0 && wake.WaitOne(wait)) continue;
                if (stopped || !visible) continue;
                double start = Now;
                if (DwmFlush() != 0 || Now-start < .002) Thread.Sleep(6);
                if (stopped || !visible || Interlocked.Exchange(ref pending,1) != 0) continue;
                try { owner.BeginInvoke((Action)Tick); }
                catch (InvalidOperationException) { Interlocked.Exchange(ref pending,0); }
            }
        }

        public static double Ease(double a)
        {
            a = Math.Min(1,Math.Max(0,a));
            return a*a*(3-2*a);
        }

        // Exact critically damped solution. Retargeting preserves velocity.
        public static void Follow(ref double position, ref double velocity, double goal, double dt)
        {
            const double rate = 34;
            double offset = position-goal, k = velocity+rate*offset, decay = Math.Exp(-rate*dt);
            position = goal+(offset+dt*k)*decay;
            velocity = (velocity-rate*dt*k)*decay;
        }

        void Track(double now, double dt)
        {
            Point p = Cursor.Position, c = centre();
            double dx = (p.X-c.X)/scale, dy = (p.Y-c.Y)/scale;
            if (p != previous) { previous = p; lastMove = now; }
            double length = Math.Sqrt(150*150+dx*dx+dy*dy);
            if (now-lastMove < 2.7)
            {
                tx = 38*dx/length;
                ty = 22*dy/length;
                glance = now;
            }
            else if (now >= glance)
            {
                tx = random.Next(-24,25);
                ty = random.Next(-10,11);
                glance = now+1.7+2*random.NextDouble();
            }
            Follow(ref gx,ref vx,tx,dt);
            Follow(ref gy,ref vy,ty,dt);
            double target = .39+.021*Math.Sin(1.91*now)+.012*Math.Sin(3.25*now)-.036*150/length;
            pupil += (target-pupil)*(1-Math.Exp(-dt*4));
        }

        void Tick()
        {
            try
            {
                if (stopped || !visible) return;
                double now = Now, dt = Math.Min(.08,now-last);
                last = now;
                if (now > nextBlink)
                {
                    blinkStart = now;
                    nextBlink = now+(awake ? 2.8 : 3.1)+random.NextDouble()*2.8;
                }
                double age = now-blinkStart;
                if (awake)
                {
                    Track(now,dt);
                    blink = age < .097 ? Ease(age/.097) : 1-Ease((age-.097)/.159);
                }
                else
                {
                    twitch = age < .42 ? Math.Sin(4*Math.PI*age/.42)*Math.Sin(Math.PI*age/.42) : 0;
                    if (age >= .42 && now >= transitionEnd)
                        Volatile.Write(ref sleep,Math.Max(1,(int)((nextBlink-now)*1000)-10));
                }
                repaint();
            }
            finally { Interlocked.Exchange(ref pending,0); }
        }

        public Bitmap Render(double x, double y, double open, double size, double flutter, double time)
        {
            // A downwards glance draws the upper lid part way down with it.
            double amount = open*(1-.145*Ease(y/22));
            double position = 30*amount;
            int i = (int)position, j = Math.Min(30,i+1);
            if (open < .001)
            {
                position = Math.Abs(flutter)*10;
                int k = (int)position;
                i = k == 0 ? 0 : 30+2*k-(flutter < 0 ? 1 : 0);
                j = 30+2*Math.Min(10,k+1)-(flutter < 0 ? 1 : 0);
            }
            gpu.Render(lids[i],lids[j],(float)(position-Math.Floor(position)),
                (float)x,(float)y,(float)amount,(float)size,(float)time);
            return gpu.Frame;
        }

        public void Draw(Graphics g, RectangleF bounds, double open)
        {
            Bitmap image = Render(gx,gy,open*(1-blink),pupil,twitch,Now);
            var state = g.Save();
            try
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(image,bounds);
            }
            finally { g.Restore(state); }
        }

        public void Dispose()
        {
            stopped = true;
            wake.Set();
            if (worker.Join(300)) wake.Dispose();
            gpu.Dispose();
        }
    }
}
