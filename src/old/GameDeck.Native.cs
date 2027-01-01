using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;

namespace GameDeck
{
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
    }
}
