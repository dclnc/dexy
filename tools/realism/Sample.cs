using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace Dexy
{
    // Render a repeatable gaze sweep, blink, quick reversal and rest at 50 Hz.
    static class Sample
    {
        [STAThread]
        static void Main(string[] args)
        {
            Stopwatch load = Stopwatch.StartNew();
            using (var form = new Form())
            using (var eye = new LivingEye(form,1,()=>{},()=>Point.Empty))
            using (var surface = new Bitmap(240,240))
            using (var g = Graphics.FromImage(surface))
            {
                Console.WriteLine("Direct3D hardware {0}, load {1} ms",eye.Hardware,load.ElapsedMilliseconds);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                double x=0,y=0,vx=0,vy=0;
                var times = new double[265];
                for (int i=0; i<times.Length; i++)
                {
                    double t = i/50.0;
                    double ax = 31*Math.Sin(2*Math.PI*t/3), ay = 13*Math.Sin(2*Math.PI*t/1.8);
                    if (t>2.6) { ax=t<3.2 ? -30 : t<3.85 ? 31 : 0; ay=t<3.85 ? -6 : 0; }
                    for (int k=0; k<2; k++)
                    {
                        LivingEye.Follow(ref x,ref vx,ax,.01);
                        LivingEye.Follow(ref y,ref vy,ay,.01);
                    }
                    double age = t-1.42;
                    double blink = age<.097 ? LivingEye.Ease(age/.097) : 1-LivingEye.Ease((age-.097)/.159);
                    double opening = 1-blink;
                    var timer=Stopwatch.StartNew();
                    var frame=eye.Render(x,y,opening,.38+.034*Math.Cos(t*3),0,t);
                    g.Clear(Color.FromArgb(23,25,27));
                    g.DrawImage(frame,0,0,240,240);
                    g.Flush(FlushIntention.Sync);
                    times[i]=timer.Elapsed.TotalMilliseconds;
                    if (args.Length>0) surface.Save(System.IO.Path.Combine(args[0],"loop"+i+".png"),ImageFormat.Png);
                }
                Array.Sort(times);
                Console.WriteLine("Median {0:0.00} ms, P95 {1:0.00} ms",times[132],times[251]);
            }
        }
    }
}
