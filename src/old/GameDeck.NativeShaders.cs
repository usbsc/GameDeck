using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace GameDeck
{
    // ---- Built-in upscaler: DXBC shaders and Direct3D 11 objects ----
    // Shaders are compiled offline to DXBC and stored here as byte arrays. No fxc is needed on the target machine.

    // A small COM-like vtable helper. The first slot of every Direct3D 11 object is QueryInterface.
    public static class Com
    {
        public static IntPtr Call(IntPtr obj, int slot)
        {
            return Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), slot * IntPtr.Size);
        }

        public static T Fn<T>(IntPtr obj, int slot) where T : class
        {
            return (T)(object)Marshal.GetDelegateForFunctionPointer(Call(obj, slot), typeof(T));
        }

        public static void Release(IntPtr obj)
        {
            if (obj == IntPtr.Zero) return;
            try { Fn<ReleaseFn>(obj, 2)(obj); } catch { }
        }

        public static int QueryInterface(IntPtr obj, Guid id, out IntPtr result)
        {
            IntPtr local = IntPtr.Zero;
            int hr = -1;
            try { hr = Fn<QueryIidFn>(obj, 0)(obj, ref id, out local); } catch { }
            result = local;
            return hr;
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate uint ReleaseFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate int QueryIidFn(IntPtr self, ref Guid id, out IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate int PresentFn(IntPtr self, uint sync, uint flags);
    }

    // Shared Direct3D 11 device. Created on first use by the upscaler process.
    public static class UscaleGpu
    {
        public const int D3dDriverHardware = 1;
        public const int D3d11SdkVersion = 7;
        public const int FeatureLevel11_0 = 0xB000;

        [DllImport("d3d11.dll")] public static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr featureLevels, uint levelCount, uint sdkVersion, out IntPtr device, out int featureLevel, out IntPtr context);
        [DllImport("d3d11.dll")] public static extern int D3D11CreateQuery(IntPtr device, IntPtr desc, IntPtr outer, out IntPtr query);

        public static IntPtr Device, Context, Factory, Adapter;
        public static bool Ready;

        public static bool Init(int deviceIndex)
        {
            try
            {
                IntPtr dev = IntPtr.Zero, ctx = IntPtr.Zero;
                int fl = 0;
                int hr = D3D11CreateDevice(IntPtr.Zero, D3dDriverHardware, IntPtr.Zero, 0, IntPtr.Zero, 0, D3d11SdkVersion, out dev, out fl, out ctx);
                if (hr < 0 || dev == IntPtr.Zero) return false;
                Device = dev;
                Context = ctx;
                Ready = true;
                return true;
            }
            catch (Exception ex) { AppLog.Error("d3d init", ex); Ready = false; return false; }
        }
    }
}
