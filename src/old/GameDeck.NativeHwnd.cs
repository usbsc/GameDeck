using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace GameDeck
{
    // [module native] pure Win32 / GDI. No WPF types.
    // Window, cursor and GDI helpers. The upscaler fallback uses these.
    public static class NativeFs
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECTL { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] public static extern IntPtr GetDesktopWindow();
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetWindowDC(IntPtr h);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECTL rect);
        [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECTL rect);
        [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT pt);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT pt);
        [DllImport("user32.dll")] public static extern bool ClipCursor(ref RECTL rect);
        [DllImport("user32.dll")] public static extern bool ClipCursor(IntPtr none);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
        [DllImport("user32.dll")] public static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();

        public delegate bool EnumProc(IntPtr h, IntPtr lParam);

        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
        [DllImport("gdi32.dll")] public static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
        [DllImport("gdi32.dll")] public static extern bool SetStretchBltMode(IntPtr dc, int mode);

        public const uint Srccopy = 0x00CC0020;
        public const int StretchModeBlackOnWhite = 3;
        public const int StretchModeColorOnColor = 4;

        // The biggest visible top-level window of the given processes, frame or not.
        public static IntPtr FindHidden(int[] pids, IntPtr exclude, int minWidth, int minHeight)
        {
            if (pids == null || pids.Length == 0) return IntPtr.Zero;
            IntPtr best = IntPtr.Zero;
            long bestArea = 0;
            EnumProc proc = delegate(IntPtr h, IntPtr l)
            {
                try
                {
                    if (h == exclude || !IsWindowVisible(h) || IsIconic(h)) return true;
                    int pid;
                    GetWindowThreadProcessId(h, out pid);
                    if (Array.IndexOf(pids, pid) < 0) return true;
                    RECTL rc;
                    if (!GetWindowRect(h, out rc)) return true;
                    int w = rc.Right - rc.Left, ht = rc.Bottom - rc.Top;
                    if (w < minWidth || ht < minHeight) return true;
                    long area = (long)w * ht;
                    if (area > bestArea) { bestArea = area; best = h; }
                }
                catch { }
                return true;
            };
            EnumWindows(proc, IntPtr.Zero);
            return best;
        }

        public static bool ProcessAlive(int pid)
        {
            if (pid <= 0) return false;
            try { Process p = Process.GetProcessById(pid); p.Dispose(); return true; }
            catch { return false; }
        }
    }
}
