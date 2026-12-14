using System;
using System.IO;
using System.Runtime.InteropServices;
using Ptr = System.IntPtr;

namespace Dexy
{
    static class ShaderCompiler
    {
        static readonly Ptr Null = Ptr.Zero;
        [DllImport("d3dcompiler_47.dll", CharSet=CharSet.Ansi)]
        static extern int D3DCompile(byte[] text, UIntPtr length, string name, Ptr defines, Ptr include,
            string entry, string target, int flags, int flags2, out Ptr code, out Ptr errors);

        delegate Ptr GetPointer(Ptr self);
        delegate UIntPtr GetSize(Ptr self);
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

        static void Main(string[] args)
        {
            byte[] text = File.ReadAllBytes(args[0]);
            Ptr code, errors;
            int hr = D3DCompile(text, (UIntPtr)text.Length, "Eye.hlsl", Null, Null, "main", "cs_5_0", 0, 0, out code, out errors);
            try
            {
                if (hr < 0 && errors != Null)
                    throw new InvalidOperationException(Marshal.PtrToStringAnsi(Method<GetPointer>(errors,3)(errors)));
                Marshal.ThrowExceptionForHR(hr);
                byte[] bytes = new byte[Method<GetSize>(code,4)(code).ToUInt32()];
                Marshal.Copy(Method<GetPointer>(code,3)(code),bytes,0,bytes.Length);
                File.WriteAllBytes(args[1],bytes);
            }
            finally { Release(ref code); Release(ref errors); }
        }

    }
}
