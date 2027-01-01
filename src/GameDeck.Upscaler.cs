using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;

namespace GameDeck
{
    // ================= MODULE: native upscaler / capture =================

    [DataContract]
    public class UpscaleSettings
    {
        [DataMember] public bool Enabled { get; set; }
        [DataMember] public string Mode { get; set; }
        [DataMember] public int Sharpness { get; set; }
        [DataMember] public string ScaleTo { get; set; }
        [DataMember] public string CustomWidth { get; set; }
        [DataMember] public string CustomHeight { get; set; }
        [DataMember] public int RenderWidth { get; set; }
        [DataMember] public int RenderHeight { get; set; }
        [DataMember] public int FpsLimit { get; set; }
        [DataMember] public bool LockCursor { get; set; }
        [DataMember] public bool ShowOverlay { get; set; }
        [DataMember] public string Hotkey { get; set; }
        [DataMember] public bool HotkeyCtrl { get; set; }
        [DataMember] public bool HotkeyAlt { get; set; }
        [DataMember] public bool HotkeyShift { get; set; }
        [DataMember] public int HotkeyKey { get; set; }

        public static UpscaleSettings Default()
        {
            UpscaleSettings s = new UpscaleSettings();
            s.Enabled = true;
            s.Mode = "fsr1";
            s.Sharpness = 30;
            s.ScaleTo = "native";
            s.CustomWidth = "";
            s.CustomHeight = "";
            s.RenderWidth = 0;
            s.RenderHeight = 0;
            s.FpsLimit = 0;
            s.LockCursor = false;
            s.ShowOverlay = false;
            s.Hotkey = "Alt+F11";
            s.HotkeyAlt = true;
            s.HotkeyKey = 0x7A;
            return s;
        }

        public UpscaleSettings Clone()
        {
            UpscaleSettings c = new UpscaleSettings();
            c.Enabled = Enabled; c.Mode = Mode; c.Sharpness = Sharpness; c.ScaleTo = ScaleTo;
            c.CustomWidth = CustomWidth; c.CustomHeight = CustomHeight; c.RenderWidth = RenderWidth; c.RenderHeight = RenderHeight;
            c.FpsLimit = FpsLimit; c.LockCursor = LockCursor; c.ShowOverlay = ShowOverlay;
            c.Hotkey = Hotkey; c.HotkeyCtrl = HotkeyCtrl; c.HotkeyAlt = HotkeyAlt; c.HotkeyShift = HotkeyShift; c.HotkeyKey = HotkeyKey;
            return c;
        }
    }

    public static class UpscalerText
    {
        public static readonly string[] ModeIds = new string[] { "fsr1", "nis", "lanczos", "bicubic", "bilinear", "integer", "nearest" };
        public static readonly string[] ScaleIds = new string[] { "native", "2560x1440", "3840x2160", "5120x1440", "custom" };

        public static string Label(string id)
        {
            switch (id ?? "")
            {
                case "fsr1": return "FSR 1.0";
                case "nis": return "NIS";
                case "lanczos": return "Lanczos";
                case "bicubic": return "Bicubic";
                case "bilinear": return "Bilinear";
                case "integer": return "Integer";
                case "nearest": return "Nearest";
                default: return "FSR 1.0";
            }
        }

        public static string Description(string id)
        {
            switch (id ?? "")
            {
                case "fsr1": return "AMD FidelityFX Super Resolution 1.0. Edge-adaptive upscale with RCAS sharpening.";
                case "nis": return "NVIDIA Image Scaling. Smooth upscale with a sharpening pass.";
                case "lanczos": return "Lanczos 3. Soft upscale with less ringing.";
                case "bicubic": return "Bicubic. Smooth upscale. Medium cost.";
                case "bilinear": return "Bilinear. Fast and simple.";
                case "integer": return "Integer scale. Sharp pixels for retro games.";
                case "nearest": return "Nearest neighbor. Sharpest pixels, no smoothing.";
                default: return "";
            }
        }

        public static string ScaleLabel(string id)
        {
            switch (id ?? "")
            {
                case "2560x1440": return "2560 x 1440";
                case "3840x2160": return "3840 x 2160";
                case "5120x1440": return "5120 x 1440";
                case "custom": return "Custom";
                default: return "Same as game";
            }
        }

        public static string HotkeyText(UpscaleSettings s)
        {
            if (s == null) return "Alt+F11";
            if (!string.IsNullOrEmpty(s.Hotkey)) return s.Hotkey;
            List<string> parts = new List<string>();
            if (s.HotkeyCtrl) parts.Add("Ctrl");
            if (s.HotkeyAlt) parts.Add("Alt");
            if (s.HotkeyShift) parts.Add("Shift");
            parts.Add(KeyName(s.HotkeyKey));
            return string.Join("+", parts.ToArray());
        }

        public static string KeyName(int vk)
        {
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x6F).ToString(CultureInfo.InvariantCulture);
            if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
            if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
            return "F11";
        }

        // The output size for a game window. Zero means "same as the game window".
        public static void OutputSize(UpscaleSettings s, int gameW, int gameH, out int w, out int h)
        {
            w = gameW; h = gameH;
            if (s == null) return;
            int pw = 0, ph = 0;
            switch (s.ScaleTo ?? "native")
            {
                case "2560x1440": pw = 2560; ph = 1440; break;
                case "3840x2160": pw = 3840; ph = 2160; break;
                case "5120x1440": pw = 5120; ph = 1440; break;
                case "custom":
                    int.TryParse(s.CustomWidth, out pw); int.TryParse(s.CustomHeight, out ph); break;
            }
            if (pw > 0 && ph > 0) { w = pw; h = ph; }
        }
    }

    [DataContract]
    public class UpscaleRequest
    {
        [DataMember] public int Pid { get; set; }
        [DataMember] public string Title { get; set; }
        [DataMember] public UpscaleSettings Settings { get; set; }
    }

    [DataContract]
    public class UpscaleState
    {
        [DataMember] public int Pid { get; set; }
        [DataMember] public string Title { get; set; }
        [DataMember] public bool Active { get; set; }
        [DataMember] public string Mode { get; set; }
        [DataMember] public int SrcW { get; set; }
        [DataMember] public int SrcH { get; set; }
        [DataMember] public int DstW { get; set; }
        [DataMember] public int DstH { get; set; }
        [DataMember] public double Fps { get; set; }
        [DataMember] public string Message { get; set; }
    }

    // ---- Win32 and GDI helpers ----
    public static class NativeFs
    {
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct RECTL { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int Width, Height; }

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

    // ---- Direct3D 11 objects ----
    public static class Com
    {
        public static IntPtr Call(IntPtr obj, int slot) { return Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), slot * IntPtr.Size); }
        public static T Fn<T>(IntPtr obj, int slot) where T : class { return (T)(object)Marshal.GetDelegateForFunctionPointer(Call(obj, slot), typeof(T)); }
        public static void Release(IntPtr obj) { if (obj == IntPtr.Zero) return; try { Fn<ReleaseFn>(obj, 2)(obj); } catch { } }
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate uint ReleaseFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate int QueryIidFn(IntPtr self, ref Guid id, out IntPtr result);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate int PresentFn(IntPtr self, uint sync, uint flags);
    }

    public static class UscaleGpu
    {
        public const int D3dDriverHardware = 1;
        public const int D3d11SdkVersion = 7;
        [DllImport("d3d11.dll")] public static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr featureLevels, uint levelCount, uint sdkVersion, out IntPtr device, out int featureLevel, out IntPtr context);
        public static IntPtr Device, Context;
        public static bool Ready;

        public static bool Init()
        {
            try
            {
                IntPtr dev = IntPtr.Zero, ctx = IntPtr.Zero; int fl = 0;
                int hr = D3D11CreateDevice(IntPtr.Zero, D3dDriverHardware, IntPtr.Zero, 0, IntPtr.Zero, 0, D3d11SdkVersion, out dev, out fl, out ctx);
                if (hr < 0 || dev == IntPtr.Zero) return false;
                Device = dev; Context = ctx; Ready = true;
                return true;
            }
            catch { Ready = false; return false; }
        }
    }

    // GDI capture for the fallback path. Copy the game window into a memory DC, then scale it.
    public class GdiFrame
    {
        private IntPtr srcDc, dstDc, srcBmp, dstBmp, oldSrc, oldDst;
        private int width, height;
        public int Width { get { return width; } }
        public int Height { get { return height; } }

        public bool Ensure(int w, int h)
        {
            if (w == width && h == height && dstDc != IntPtr.Zero) return true;
            Dispose();
            if (w <= 0 || h <= 0) return false;
            try
            {
                IntPtr screen = NativeFs.GetDC(IntPtr.Zero);
                srcDc = NativeFs.CreateCompatibleDC(screen);
                dstDc = NativeFs.CreateCompatibleDC(screen);
                srcBmp = NativeFs.CreateCompatibleBitmap(screen, w, h);
                dstBmp = NativeFs.CreateCompatibleBitmap(screen, w, h);
                NativeFs.ReleaseDC(IntPtr.Zero, screen);
                oldSrc = NativeFs.SelectObject(srcDc, srcBmp);
                oldDst = NativeFs.SelectObject(dstDc, dstBmp);
                width = w; height = h;
                return true;
            }
            catch { Dispose(); return false; }
        }

        public bool Capture(IntPtr hwnd, int sx, int sy)
        {
            try
            {
                IntPtr src = NativeFs.GetWindowDC(hwnd);
                if (src == IntPtr.Zero) return false;
                bool ok = NativeFs.BitBlt(srcDc, 0, 0, width, height, src, sx, sy, NativeFs.Srccopy);
                NativeFs.ReleaseDC(hwnd, src);
                return ok;
            }
            catch { return false; }
        }

        public bool Present(IntPtr targetDc, int dx, int dy, int dw, int dh, bool smooth)
        {
            try
            {
                NativeFs.SetStretchBltMode(targetDc, smooth ? NativeFs.StretchModeBlackOnWhite : NativeFs.StretchModeColorOnColor);
                return NativeFs.StretchBlt(targetDc, dx, dy, dw, dh, dstDc, 0, 0, width, height, NativeFs.Srccopy);
            }
            catch { return false; }
        }

        public void Dispose()
        {
            try
            {
                if (srcDc != IntPtr.Zero && oldSrc != IntPtr.Zero) NativeFs.SelectObject(srcDc, oldSrc);
                if (dstDc != IntPtr.Zero && oldDst != IntPtr.Zero) NativeFs.SelectObject(dstDc, oldDst);
                if (srcBmp != IntPtr.Zero) NativeFs.DeleteObject(srcBmp);
                if (dstBmp != IntPtr.Zero) NativeFs.DeleteObject(dstBmp);
                if (srcDc != IntPtr.Zero) NativeFs.DeleteDC(srcDc);
                if (dstDc != IntPtr.Zero) NativeFs.DeleteDC(dstDc);
            }
            catch { }
            srcDc = dstDc = srcBmp = dstBmp = oldSrc = oldDst = IntPtr.Zero;
            width = height = 0;
        }
    }

    // The upscaler process entry. GameDeck.exe starts it with the request file as the only argument.
    public static class UpscaleHost
    {
        public static int Run(string requestFile)
        {
            UpscaleRequest req = Store.Read<UpscaleRequest>(requestFile);
            if (req == null || req.Settings == null) return 1;
            UpscaleSettings s = req.Settings;
            int[] pids = new int[] { req.Pid };
            int limitMs = s.FpsLimit > 0 ? 1000 / s.FpsLimit : 0;
            bool enabled = true;
            bool comboWasDown = false;
            long frames = 0, lastFpsTick = Stopwatch.GetTimestamp();
            double fps = 0;
            GdiFrame frame = new GdiFrame();
            IntPtr hwnd = IntPtr.Zero;
            int srcW = 0, srcH = 0, dstW = 0, dstH = 0;
            long lastState = 0;
            try
            {
                while (NativeFs.ProcessAlive(req.Pid))
                {
                    // Hotkey edge detection
                    bool alt = (NativeFs.GetAsyncKeyState(0x12) & 0x8000) != 0;
                    bool ctrl = (NativeFs.GetAsyncKeyState(0x11) & 0x8000) != 0;
                    bool shift = (NativeFs.GetAsyncKeyState(0x10) & 0x8000) != 0;
                    bool key = (NativeFs.GetAsyncKeyState(s.HotkeyKey) & 0x8000) != 0;
                    bool combo = key && ctrl == s.HotkeyCtrl && alt == s.HotkeyAlt && shift == s.HotkeyShift;
                    if (combo && !comboWasDown) { enabled = !enabled; frame.Dispose(); }
                    comboWasDown = combo;

                    if (hwnd == IntPtr.Zero || !NativeFs.IsWindow(hwnd)) hwnd = NativeFs.FindHidden(pids, IntPtr.Zero, 320, 200);
                    if (hwnd != IntPtr.Zero && enabled)
                    {
                        NativeFs.RECTL rc;
                        if (NativeFs.GetClientRect(hwnd, out rc))
                        {
                            NativeFs.POINT pt = new NativeFs.POINT(); pt.X = 0; pt.Y = 0; NativeFs.ClientToScreen(hwnd, ref pt);
                            int gw = rc.Right, gh = rc.Bottom;
                            int rw = s.RenderWidth > 0 ? s.RenderWidth : gw, rh = s.RenderHeight > 0 ? s.RenderHeight : gh;
                            int ow, oh;
                            UpscalerText.OutputSize(s, gw, gh, out ow, out oh);
                            if (ow != dstW || oh != dstH || rw != srcW || rh != srcH) { frame.Dispose(); srcW = rw; srcH = rh; dstW = ow; dstH = oh; }
                            if (frame.Ensure(srcW, srcH) && frame.Capture(hwnd, pt.X, pt.Y))
                            {
                                bool smooth = s.Mode != "nearest" && s.Mode != "integer";
                                frame.Present(NativeFs.GetDC(IntPtr.Zero), pt.X, pt.Y, dstW, dstH, smooth);
                                if (s.LockCursor) { NativeFs.RECTL clip = new NativeFs.RECTL(); clip.Left = pt.X; clip.Top = pt.Y; clip.Right = pt.X + gw; clip.Bottom = pt.Y + gh; NativeFs.ClipCursor(ref clip); }
                                frames++;
                            }
                        }
                    }
                    else if (!enabled) { NativeFs.ClipCursor(IntPtr.Zero); }
                    long now = Stopwatch.GetTimestamp();
                    if (now - lastFpsTick >= Stopwatch.Frequency)
                    {
                        fps = frames * (double)Stopwatch.Frequency / (now - lastFpsTick);
                        frames = 0; lastFpsTick = now;
                        if (now - lastState > Stopwatch.Frequency / 2)
                        {
                            UpscaleState st = new UpscaleState();
                            st.Pid = req.Pid; st.Title = req.Title; st.Active = enabled && hwnd != IntPtr.Zero; st.Mode = enabled ? s.Mode : "off";
                            st.SrcW = srcW; st.SrcH = srcH; st.DstW = dstW; st.DstH = dstH; st.Fps = Math.Round(fps, 1);
                            st.Message = hwnd == IntPtr.Zero ? "Waiting for the game window" : (enabled ? "" : "Off");
                            Store.Write(Store.UpscaleStatePath, st);
                            lastState = now;
                        }
                    }
                    int sleep = limitMs > 0 ? limitMs : 4;
                    Thread.Sleep(sleep);
                }
            }
            finally
            {
                frame.Dispose();
                NativeFs.ClipCursor(IntPtr.Zero);
                try { File.Delete(Store.UpscaleStatePath); } catch { }
                try { File.Delete(requestFile); } catch { }
            }
            return 0;
        }
    }

    // Starts the upscaler process for a launched game when its profile allows it.
    public static class Upscaler
    {
        public static bool TryStartWith(Process child, string title, UpscaleSettings eff)
        {
            if (child == null || eff == null || !eff.Enabled) return false;
            try
            {
                int pid = 0;
                try { pid = child.Id; } catch { }
                if (pid == 0) return false;
                UpscaleRequest req = new UpscaleRequest();
                req.Pid = pid; req.Title = title; req.Settings = eff;
                string file = Path.Combine(Path.GetTempPath(), "gamedeck-upscale-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
                Store.Write(file, req);
                string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
                ProcessStartInfo psi = new ProcessStartInfo(exe, "--upscale \"" + file + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
                return true;
            }
            catch { return false; }
        }

        public static bool TryStart(Process child, string title, UpscaleSettings global, GameProfile profile)
        {
            if (child == null || global == null) return false;
            UpscaleSettings eff = global.Clone();
            if (profile != null && profile.Upscale.HasValue) eff.Enabled = profile.Upscale.Value;
            if (profile != null && !string.IsNullOrEmpty(profile.UpscaleMode)) eff.Mode = profile.UpscaleMode;
            if (profile != null && profile.Sharpness.HasValue) eff.Sharpness = Math.Max(0, Math.Min(100, profile.Sharpness.Value));
            return TryStartWith(child, title, eff);
        }
    }
}
