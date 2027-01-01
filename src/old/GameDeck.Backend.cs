using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace GameDeck
{
    [DataContract]
    public class GameProfile
    {
        [DataMember] public bool? Upscale { get; set; }
        [DataMember] public string UpscaleMode { get; set; }
        [DataMember] public int? Sharpness { get; set; }
        [DataMember] public string WorkingDir { get; set; }
        [DataMember] public string EnvVars { get; set; }
        [DataMember] public string PreLaunch { get; set; }
        [DataMember] public string PostExit { get; set; }
        [DataMember] public string Priority { get; set; }
        [DataMember] public bool DirectExe { get; set; }
        [DataMember] public string CustomExe { get; set; }
        [DataMember] public bool Favorite { get; set; }
        [DataMember] public double PlaySeconds { get; set; }
        [DataMember] public long LastPlayedUtc { get; set; }
    }

    public static class LaunchConfig
    {
        public static Dictionary<string, string> ParseEnv(string text)
        {
            Dictionary<string, string> vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(text)) return vars;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string name = line.Substring(0, eq).Trim();
                string value = line.Substring(eq + 1).Trim();
                if (value.Length >= 2 && value.StartsWith("\"", StringComparison.Ordinal) && value.EndsWith("\"", StringComparison.Ordinal))
                    value = value.Substring(1, value.Length - 2);
                if (name.Length > 0) vars[name] = value;
            }
            return vars;
        }

        public static bool TryParsePriority(string text, out ProcessPriorityClass value)
        {
            switch ((text ?? "").Trim().ToLowerInvariant())
            {
                case "high": value = ProcessPriorityClass.High; return true;
                case "abovenormal": value = ProcessPriorityClass.AboveNormal; return true;
                case "normal": value = ProcessPriorityClass.Normal; return true;
                default: value = ProcessPriorityClass.Normal; return false;
            }
        }

        public static string PriorityLabel(string text)
        {
            switch ((text ?? "").Trim().ToLowerInvariant())
            {
                case "high": return "High";
                case "abovenormal": return "Above Normal";
                default: return "Normal";
            }
        }

        public static string FormatPlayTime(double seconds)
        {
            if (seconds < 60) return "Not played yet";
            int minutes = (int)(seconds / 60);
            if (minutes < 60) return minutes.ToString(CultureInfo.InvariantCulture) + " min played";
            double hours = minutes / 60.0;
            if (hours < 10) return string.Format(CultureInfo.InvariantCulture, "{0:0.0} hours played", hours);
            return string.Format(CultureInfo.InvariantCulture, "{0:0} hours played", Math.Round(hours));
        }

        public static string FormatLastPlayed(long ticksUtc)
        {
            if (ticksUtc <= 0) return "";
            try
            {
                DateTime when = new DateTime(ticksUtc, DateTimeKind.Utc).ToLocalTime();
                TimeSpan age = DateTime.Now - when;
                if (age < TimeSpan.Zero) age = TimeSpan.Zero;
                if (age.TotalMinutes < 1) return "Last played just now";
                if (age.TotalMinutes < 60) return "Last played " + ((int)age.TotalMinutes).ToString(CultureInfo.InvariantCulture) + " min ago";
                if (age.TotalHours < 24) return "Last played " + ((int)age.TotalHours).ToString(CultureInfo.InvariantCulture) + " h ago";
                if (age.TotalDays < 7) return "Last played " + ((int)age.TotalDays).ToString(CultureInfo.InvariantCulture) + " d ago";
                return "Last played " + when.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
            }
            catch { return ""; }
        }

        public static string ExpandPath(string text)
        {
            string t = (text ?? "").Trim().Trim('"');
            if (t.Length == 0) return "";
            return Environment.ExpandEnvironmentVariables(t);
        }
    }

    public static class LibraryStore
    {
        public static string UpscaleStatePath { get { return Path.Combine(AppLog.DataDir, "upscale.json"); } }

        public static T Read<T>(string path) where T : class
        {
            if (!File.Exists(path)) return null;
            try
            {
                using (FileStream fs = File.OpenRead(path))
                {
                    DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(T));
                    return serializer.ReadObject(fs) as T;
                }
            }
            catch (Exception ex) { AppLog.Error("read " + Path.GetFileName(path), ex); return null; }
        }

        // The content is hot: the upscaler uses it for its state, the launcher for the library.
        public static void Write<T>(string path, T value)
        {
            string temp = path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (MemoryStream ms = new MemoryStream())
                {
                    DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(T));
                    serializer.WriteObject(ms, value);
                    File.WriteAllBytes(temp, ms.ToArray());
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            catch (Exception ex)
            {
                AppLog.Error("write " + Path.GetFileName(path), ex);
                try { if (File.Exists(temp)) { File.Copy(temp, path, true); File.Delete(temp); } } catch { }
            }
        }
    }
}
