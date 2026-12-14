using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Ptr = System.IntPtr;

namespace Dexy
{
    // One compute pass, with a staging texture for the existing WinForms paint path.
    // Only the subset of d3d11.h needed here. All calls run on the window thread.
    sealed class EyeDevice : IDisposable
    {
        public const int Size = 320;
        const int RowBytes = Size * 4;
        public bool Hardware { get; private set; }
        public readonly Bitmap Frame = new Bitmap(Size, Size, PixelFormat.Format32bppPArgb);
        Ptr device, context, shader, parameters, skin, skinView, adjacent, adjacentView, output, outputView, staging;
        static readonly Ptr Null = Ptr.Zero;

        [DllImport("d3d11.dll")]
        static extern int D3D11CreateDevice(Ptr adapter, int driver, Ptr software, uint flags,
            int[] levels, uint count, uint sdk, out Ptr device, out int chosen, out Ptr context);

        [DllImport("kernel32.dll", EntryPoint="RtlMoveMemory")]
        static extern void Copy(Ptr dest, Ptr source, UIntPtr size);

        [StructLayout(LayoutKind.Sequential)]
        struct Mapped { public Ptr Data; public int Pitch, Depth; }

        delegate int MakeResource(Ptr self, int[] desc, Ptr data, out Ptr resource);
        delegate int MakeView(Ptr self, Ptr texture, Ptr desc, out Ptr view);
        delegate int MakeShader(Ptr self, Ptr code, UIntPtr size, Ptr linkage, out Ptr result);
        delegate void Bind(Ptr self, int start, int count, ref Ptr resource);
        delegate void BindWrite(Ptr self, int start, int count, ref Ptr resource, Ptr counts);
        delegate void BindShader(Ptr self, Ptr shader, Ptr instances, int count);
        delegate void Dispatch(Ptr self, int x, int y, int z);
        delegate void Update(Ptr self, Ptr dest, int sub, Ptr box, Ptr source, int stride, int depth);
        delegate void CopyResource(Ptr self, Ptr dest, Ptr source);
        delegate int Map(Ptr self, Ptr resource, int sub, int mode, int flags, out Mapped result);
        delegate void Unmap(Ptr self, Ptr resource, int sub);
        readonly Update update;
        readonly Dispatch dispatch;
        readonly CopyResource copy;
        readonly Map map;
        readonly Unmap unmap;

        static T Method<T>(Ptr obj, int slot) where T:class
        {
            Ptr address = Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), slot * Ptr.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
        }

        static void Release(ref Ptr obj)
        {
            if (obj != Null) Marshal.Release(obj);
            obj = Null;
        }

        unsafe void LoadShader()
        {
            using (var stream = typeof(EyeDevice).Assembly.GetManifestResourceStream("Eye.cso"))
            using (var reader = new BinaryReader(stream))
            {
                byte[] code = reader.ReadBytes((int)stream.Length);
                fixed (byte* bytes = code)
                    Marshal.ThrowExceptionForHR(Method<MakeShader>(device,18)(device,(Ptr)bytes,(UIntPtr)code.Length,Null,out shader));
            }
        }

        Ptr Texture(int usage, int bind, int access)
        {
            // DXGI_FORMAT_R8G8B8A8_UNORM, single sample, one mip.
            int[] desc = {Size, Size, 1, 1, 28, 1, 0, usage, bind, access, 0};
            Ptr resource;
            Marshal.ThrowExceptionForHR(Method<MakeResource>(device,5)(device,desc,Null,out resource));
            return resource;
        }

        public EyeDevice()
        {
            try
            {
                int level;
                int[] levels = {0xb000};
                Hardware = D3D11CreateDevice(Null,1,Null,0,levels,1,7,out device,out level,out context) >= 0;
                if (!Hardware)
                    Marshal.ThrowExceptionForHR(D3D11CreateDevice(Null,5,Null,0,levels,1,7,out device,out level,out context));
                LoadShader();
                int[] desc = {32,0,4,0,0,0};
                Marshal.ThrowExceptionForHR(Method<MakeResource>(device,3)(device,desc,Null,out parameters));
                skin = Texture(0,8,0);
                adjacent = Texture(0,8,0);
                output = Texture(0,128,0);
                staging = Texture(3,0,0x20000);
                Marshal.ThrowExceptionForHR(Method<MakeView>(device,7)(device,skin,Null,out skinView));
                Marshal.ThrowExceptionForHR(Method<MakeView>(device,7)(device,adjacent,Null,out adjacentView));
                Marshal.ThrowExceptionForHR(Method<MakeView>(device,8)(device,output,Null,out outputView));

                // ID3D11DeviceContext::CSSet* and per-frame methods.
                Method<Bind>(context,67)(context,0,1,ref skinView);
                Method<Bind>(context,67)(context,1,1,ref adjacentView);
                Method<BindWrite>(context,68)(context,0,1,ref outputView,Null);
                Method<BindShader>(context,69)(context,shader,Null,0);
                Method<Bind>(context,71)(context,0,1,ref parameters);
                update = Method<Update>(context,48);
                dispatch = Method<Dispatch>(context,41);
                copy = Method<CopyResource>(context,47);
                map = Method<Map>(context,14);
                unmap = Method<Unmap>(context,15);
            }
            catch { Dispose(); throw; }
        }

        int[] lastLayer, lastAdjacent;
        readonly float[] state = new float[8];

        public unsafe void Render(int[] layer, int[] next, float blend, float x, float y, float aperture, float pupil, float time)
        {
            if (layer != lastLayer)
            {
                fixed (int* pixels = layer) update(context,skin,0,Null,(Ptr)pixels,RowBytes,0);
                lastLayer = layer;
            }
            if (next != lastAdjacent)
            {
                fixed (int* pixels = next) update(context,adjacent,0,Null,(Ptr)pixels,RowBytes,0);
                lastAdjacent = next;
            }
            state[5]=blend;
            state[0]=x; state[1]=y; state[2]=aperture; state[3]=pupil; state[4]=time;
            fixed (float* values = state) update(context,parameters,0,Null,(Ptr)values,0,0);
            dispatch(context,Size/8,Size/8,1);
            copy(context,staging,output);
            Mapped data;
            Marshal.ThrowExceptionForHR(map(context,staging,0,1,0,out data));
            try
            {
                var bits=Frame.LockBits(new Rectangle(0,0,Size,Size),ImageLockMode.WriteOnly,Frame.PixelFormat);
                try
                {
                    if (bits.Stride == RowBytes && data.Pitch == RowBytes)
                        Copy(bits.Scan0,data.Data,(UIntPtr)(RowBytes*Size));
                    else for (int i=0;i<Size;i++)
                        Copy(bits.Scan0+i*bits.Stride,data.Data+i*data.Pitch,(UIntPtr)RowBytes);
                }
                finally { Frame.UnlockBits(bits); }
            }
            finally { unmap(context,staging,0); }
        }

        public void Dispose()
        {
            Release(ref staging); Release(ref outputView); Release(ref output);
            Release(ref adjacentView); Release(ref adjacent);
            Release(ref skinView); Release(ref skin); Release(ref parameters);
            Release(ref shader); Release(ref context); Release(ref device);
            Frame.Dispose();
        }
    }
}
