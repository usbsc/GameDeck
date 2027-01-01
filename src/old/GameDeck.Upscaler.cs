using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace GameDeck
{
    // ---- Built-in upscaler: settings, capture, algorithms, overlay ----

    [DataContract]
    public class UpscaleSettings
    {
        [DataMember] public bool Enabled { get; set; }            // upscale at game start
        [DataMember] public string Mode { get; set; }             // fsr1 | nis | lanczos | bicubic | bilinear | integer | nearest
        [DataMember] public int Sharpness { get; set; }           // 0..100
        [DataMember] public string ScaleTo { get; set; }          // native | 2560x1440 | 3840x2160 | custom
        [DataMember] public string CustomWidth { get; set; }
        [DataMember] public string CustomHeight { get; set; }
        [DataMember] public int RenderWidth { get; set; }         // 0 = game window size
        [DataMember] public int RenderHeight { get; set; }
        [DataMember] public int FpsLimit { get; set; }            // 0 = off
        [DataMember] public bool LockCursor { get; set; }
        [DataMember] public bool ShowOverlay { get; set; }
        [DataMember] public string Hotkey { get; set; }           // "Alt+F11"
        [DataMember] public bool HotkeyCtrl { get; set; }
        [DataMember] public bool HotkeyAlt { get; set; }
        [DataMember] public bool HotkeyShift { get; set; }
        [DataMember] public int HotkeyKey { get; set; }           // virtual key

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
                case "nis": return "NVIDIA Image Scaling. Three-lobe filter with a sharpening pass.";
                case "lanczos": return "Lanczos 3. Soft upscale with less ringing.";
                case "bicubic": return "Bicubic. Smooth upscale. Medium cost.";
                case "bilinear": return "Bilinear. Fast and simple.";
                case "integer": return "Integer scale. Sharp pixels for retro games. Same aspect ratio only.";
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
                case "custom": return "Custom";
                default: return "Same as screen";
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
    }

    // The short hand-off record between the launcher and the upscaler process.
    [DataContract]
    public class UpscaleRequest
    {
        [DataMember] public int Pid { get; set; }
        [DataMember] public string Title { get; set; }
        [DataMember] public UpscaleSettings Settings { get; set; }
        [DataMember] public string Mode { get; set; }
        [DataMember] public int Sharpness { get; set; }
    }

    public static class Upscaler
    {
        public const string ExeName = "GameDeck.Upscaler.exe";

        // The helper exe lives next to GameDeck.exe. The command line has the request file as its only argument.
        public static bool TryStart(Process child, string title, UpscaleSettings global, GameProfile profile)
        {
            if (child == null || global == null || title == null) return false;
            try
            {
                string dir = Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
                string exe = Path.Combine(dir, ExeName);
                if (!File.Exists(exe)) { AppLog.Error("upscaler", new FileNotFoundException("Helper not found: " + exe)); return false; }
                UpscaleSettings eff = global.Clone();
                if (profile != null && profile.Upscale.HasValue) eff.Enabled = profile.Upscale.Value;
                if (!eff.Enabled) return false;
                if (profile != null && !string.IsNullOrEmpty(profile.UpscaleMode)) eff.Mode = profile.UpscaleMode;
                if (profile != null && profile.Sharpness.HasValue) eff.Sharpness = Math.Max(0, Math.Min(100, profile.Sharpness.Value));
                UpscaleRequest req = new UpscaleRequest();
                try { req.Pid = child.Id; } catch { req.Pid = 0; }
                req.Title = title;
                req.Settings = eff;
                string file = Path.Combine(Path.GetTempPath(), "gamedeck-upscale-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
                LibraryStore.Write(file, req);
                ProcessStartInfo psi = new ProcessStartInfo(exe, "\"" + file + "\"");
                psi.UseShellExecute = false;
                psi.WorkingDirectory = dir;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
                return true;
            }
            catch (Exception ex) { AppLog.Error("upscaler start", ex); return false; }
        }
    }

    // Native Direct3D 11 objects of the upscale session. The compute shader path uses them.
    public static class UscaleGpu
    {
        public static IntPtr Device, Context, Factory, Adapter;
        public static bool Ready;

        public static bool Init(int deviceIndex)
        {
            try
            {
                IntPtr dev = IntPtr.Zero;
                int fl = 0;
                IntPtr ctx = IntPtr.Zero;
                int hr = UscaleNative.D3D11CreateDevice(IntPtr.Zero, UscaleNative.D3dDriverHardware, IntPtr.Zero, 0, IntPtr.Zero, 0, UscaleNative.D3d11SdkVersion, out dev, out fl, out ctx);
                if (hr < 0 || dev == IntPtr.Zero) return false;
                Device = dev;
                Context = ctx;
                IntPtr dxgi = IntPtr.Zero;
                if (UscaleNative.QueryInterface(dev, new Guid("54EC77FA-1377-44E6-8C32-88FD5F44C84C"), out dxgi) == 0 && dxgi != IntPtr.Zero)
                {
                    IntPtr ad = IntPtr.Zero;
                    UscaleNative.Fn<UscaleNative.QueryIidFn>(dxgi, 7)(dxgi, ref EmptyId, out ad);
                    if (ad != IntPtr.Zero)
                    {
                        Adapter = ad;
                        IntPtr fac = IntPtr.Zero;
                        UscaleNative.Fn<UscaleNative.QueryIidFn>(ad, 6)(ad, ref EmptyId, out fac);
                        if (fac != IntPtr.Zero) Factory = fac;
                    }
                    UscaleNative.Release(dxgi);
                }
                Ready = true;
                return true;
            }
            catch (Exception ex) { AppLog.Error("d3d init", ex); Ready = false; return false; }
        }

        private static Guid EmptyId = Guid.Empty;

        public static IntPtr LoadShader(string path)
        {
            if (!Ready || string.IsNullOrEmpty(path) || !File.Exists(path)) return IntPtr.Zero;
            try
            {
                byte[] data = File.ReadAllBytes(path);
                IntPtr buf = Marshal.AllocHGlobal(data.Length);
                try
                {
                    Marshal.Copy(data, 0, buf, data.Length);
                    IntPtr shader = IntPtr.Zero;
                    int hr = UscaleNative.Fn<UscaleNative.CreateShaderFn>(Device, 5)(Device, buf, (uint)data.Length, IntPtr.Zero, out shader);
                    return hr >= 0 ? shader : IntPtr.Zero;
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            catch (Exception ex) { AppLog.Error("shader load", ex); return IntPtr.Zero; }
        }
    }

    // Frame rate limiter that uses a high-resolution waitable timer.
    public static class FrameClock
    {
        [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint period);
        [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint period);

        public static void RaiseResolution() { try { timeBeginPeriod(1); } catch { } }
        public static void LowerResolution() { try { timeEndPeriod(1); } catch { } }
    }
}
