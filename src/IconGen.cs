// Build-time tool: writes dexy.ico (and optionally a 256px PNG preview).
using System.Drawing.Imaging;
using System.IO;

namespace Dexy
{
    static class IconGen
    {
        static int Main(string[] args)
        {
            File.WriteAllBytes(args[0], Art.BuildIco(new[] { 16, 20, 24, 32, 40, 48, 64, 256 }));
            if (args.Length > 1)
                using (var bmp = Art.Render(256)) bmp.Save(args[1], ImageFormat.Png);
            return 0;
        }
    }
}
