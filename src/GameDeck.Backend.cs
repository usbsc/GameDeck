using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace GameDeck
{
    // ================= MODULE: backend =================
    // Library data, JSON cache, scanner and launcher.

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
        [DataMember] public string Affinity { get; set; }
        [DataMember] public string LaunchMode { get; set; }
        [DataMember] public string LaunchArgs { get; set; }
        [DataMember] public bool DirectExe { get; set; }
        [DataMember] public string CustomExe { get; set; }
        [DataMember] public bool Favorite { get; set; }
        [DataMember] public bool Hidden { get; set; }
        [DataMember] public string SaveDir { get; set; }
        [DataMember] public string CoverPath { get; set; }
        [DataMember] public string BannerPath { get; set; }
        [DataMember] public double PlaySeconds { get; set; }
        [DataMember] public long LastPlayedUtc { get; set; }
    }

    [DataContract]
    public class Game
    {
        [DataMember] public string Id { get; set; }
        [DataMember] public string Name { get; set; }
        [DataMember] public string Source { get; set; }
        [DataMember] public string ExePath { get; set; }
        [DataMember] public string InstallDir { get; set; }
        [DataMember] public string LaunchUri { get; set; }
        [DataMember] public long SizeBytes { get; set; }
        [DataMember] public string Description { get; set; }
        [DataMember] public string IconPath { get; set; }
        [DataMember] public string CoverPath { get; set; }
        [DataMember] public string BannerPath { get; set; }
        [DataMember] public bool Custom { get; set; }
        [DataMember] public string Category { get; set; }

        public string SourceLabel
        {
            get
            {
                switch (Source ?? "")
                {
                    case "steam": return "Steam";
                    case "epic": return "Epic Games";
                    case "gog": return "GOG";
                    case "xbox": return "Xbox";
                    case "battlenet": return "Battle.net";
                    case "ea": return "EA";
                    case "ubisoft": return "Ubisoft";
                    case "roblox": return "Roblox";
                    case "local": return "Local";
                    default: return string.IsNullOrEmpty(Source) ? "Local" : Source;
                }
            }
        }
    }

    public static class AppLog
    {
        public static string DataDir { get { return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + "\\GameDeck"; } }

        public static void Info(string what)
        {
            try { File.AppendAllText(Path.Combine(DataDir, "log.txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  " + what + Environment.NewLine); } catch { }
        }
    }

    public static class Store
    {
        public static string CatalogPath { get { return Path.Combine(AppLog.DataDir, "catalog.json"); } }
        public static string CustomPath { get { return Path.Combine(AppLog.DataDir, "custom-games.json"); } }
        public static string SettingsPath { get { return Path.Combine(AppLog.DataDir, "settings.json"); } }
        public static string UpscaleStatePath { get { return Path.Combine(AppLog.DataDir, "upscale.json"); } }

        public static T Read<T>(string path) where T : class
        {
            if (!File.Exists(path)) return null;
            try
            {
                using (FileStream fs = File.OpenRead(path))
                {
                    DataContractJsonSerializer s = new DataContractJsonSerializer(typeof(T));
                    return s.ReadObject(fs) as T;
                }
            }
            catch { return null; }
        }

        public static void Write<T>(string path, T value)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (MemoryStream ms = new MemoryStream())
                {
                    DataContractJsonSerializer s = new DataContractJsonSerializer(typeof(T));
                    s.WriteObject(ms, value);
                    string tmp = path + ".tmp";
                    File.WriteAllBytes(tmp, ms.ToArray());
                    if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
                }
            }
            catch { }
        }

        public static long DirSize(string dir)
        {
            long total = 0;
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                    try { total += new FileInfo(f).Length; } catch { }
            }
            catch { }
            return total;
        }
    }

    [DataContract]
    public class AppSettings
    {
        [DataMember] public string Theme { get; set; }
        [DataMember] public string UiScale { get; set; }
        [DataMember] public string Sort { get; set; }
        [DataMember] public string Layout { get; set; }
        [DataMember] public string DefaultMode { get; set; }
        [DataMember] public bool RailCollapsed { get; set; }
        [DataMember] public double WindowLeft { get; set; }
        [DataMember] public double WindowTop { get; set; }
        [DataMember] public double WindowWidth { get; set; }
        [DataMember] public double WindowHeight { get; set; }
        [DataMember] public bool WindowMaximized { get; set; }
        [DataMember] public UpscaleSettings Upscale { get; set; }
        [DataMember] public Dictionary<string, GameProfile> Profiles { get; set; }

        public static AppSettings Load()
        {
            AppSettings s = Store.Read<AppSettings>(Store.SettingsPath);
            if (s == null) s = new AppSettings();
            if (string.IsNullOrEmpty(s.Theme)) s.Theme = "dark";
            if (string.IsNullOrEmpty(s.UiScale)) s.UiScale = "auto";
            if (string.IsNullOrEmpty(s.Sort)) s.Sort = "name";
            if (string.IsNullOrEmpty(s.Layout)) s.Layout = "grid";
            if (string.IsNullOrEmpty(s.DefaultMode)) s.DefaultMode = "default";
            if (s.Upscale == null) s.Upscale = UpscaleSettings.Default();
            if (s.Upscale.Mode == null) s.Upscale.Mode = "fsr1";
            if (s.Upscale.ScaleTo == null) s.Upscale.ScaleTo = "native";
            if (s.Profiles == null) s.Profiles = new Dictionary<string, GameProfile>();
            return s;
        }

        public void Save() { Store.Write(Store.SettingsPath, this); }

        public GameProfile Profile(string id)
        {
            GameProfile p;
            if (id == null) return new GameProfile();
            if (!Profiles.TryGetValue(id, out p) || p == null) { p = new GameProfile(); Profiles[id] = p; }
            return p;
        }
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
                string value = line.Substring(eq + 1).Trim().Trim('"');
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

        public static IntPtr ParseAffinity(string text)
        {
            if (string.IsNullOrEmpty(text)) return IntPtr.Zero;
            long mask = 0;
            foreach (string part in text.Split(','))
            {
                string p = part.Trim();
                if (p.Length == 0) continue;
                int dash = p.IndexOf('-');
                try
                {
                    if (dash > 0)
                    {
                        int a = int.Parse(p.Substring(0, dash).Trim(), CultureInfo.InvariantCulture);
                        int b = int.Parse(p.Substring(dash + 1).Trim(), CultureInfo.InvariantCulture);
                        if (a < 0 || b > 63 || b < a) return IntPtr.Zero;
                        for (int i = a; i <= b; i++) mask |= 1L << i;
                    }
                    else
                    {
                        int a = int.Parse(p, CultureInfo.InvariantCulture);
                        if (a < 0 || a > 63) return IntPtr.Zero;
                        mask |= 1L << a;
                    }
                }
                catch { return IntPtr.Zero; }
            }
            return mask == 0 ? IntPtr.Zero : new IntPtr(mask);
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

    // Save folder backups. Each backup is a timestamped copy of a game's save folder,
    // stored under %LOCALAPPDATA%\GameDeck\backups. Restore copies the newest copy back.
    public static class SaveBackups
    {
        public static string RootDir { get { return Path.Combine(AppLog.DataDir, "backups"); } }

        public static string GameDir(Game g)
        {
            string id = (g != null && g.Id != null) ? g.Id : "game";
            string name = (g != null && !string.IsNullOrEmpty(g.Name)) ? g.Name : "game";
            StringBuilder safe = new StringBuilder();
            foreach (char ch in name)
            {
                if (char.IsLetterOrDigit(ch) || ch == ' ' || ch == '-' || ch == '_') safe.Append(ch);
            }
            string label = safe.ToString().Trim().Replace(' ', '-');
            if (label.Length > 32) label = label.Substring(0, 32);
            if (label.Length == 0) label = "game";
            string hash;
            using (MD5 md5 = MD5.Create())
            {
                byte[] h = md5.ComputeHash(Encoding.UTF8.GetBytes(id));
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < 4; i++) sb.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
                hash = sb.ToString();
            }
            return Path.Combine(RootDir, label + "-" + hash);
        }

        public static string Latest(Game g)
        {
            try
            {
                string dir = GameDir(g);
                if (!Directory.Exists(dir)) return null;
                string[] dirs = Directory.GetDirectories(dir);
                if (dirs.Length == 0) return null;
                Array.Sort(dirs, StringComparer.Ordinal);
                return dirs[dirs.Length - 1];
            }
            catch { return null; }
        }

        public static string Summary(Game g)
        {
            string latest = Latest(g);
            if (latest == null) return "No backups yet.";
            int files; long bytes;
            CountFiles(latest, out files, out bytes);
            string when = Directory.GetLastWriteTime(latest).ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
            return "Last backup: " + when + " (" + files + (files == 1 ? " file" : " files") + ", " + FormatSize(bytes) + ").";
        }

        public static bool Backup(Game g, string saveDir, out string message)
        {
            message = "";
            saveDir = LaunchConfig.ExpandPath(saveDir);
            if (string.IsNullOrEmpty(saveDir) || !Directory.Exists(saveDir)) { message = "Choose an existing save folder first."; return false; }
            string dest = null;
            try
            {
                dest = Path.Combine(GameDir(g), DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture));
                Directory.CreateDirectory(dest);
                string root = Path.GetFullPath(saveDir);
                if (!root.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)) root += Path.DirectorySeparatorChar;
                int files = 0; long bytes = 0;
                foreach (string f in Directory.GetFiles(saveDir, "*", SearchOption.AllDirectories))
                {
                    string full = Path.GetFullPath(f);
                    string rel = full.Substring(root.Length);
                    string target = Path.Combine(dest, rel);
                    string parent = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                    File.Copy(full, target, true);
                    files++;
                    try { bytes += new FileInfo(full).Length; } catch { }
                }
                if (files == 0)
                {
                    try { Directory.Delete(dest, true); } catch { }
                    message = "The save folder is empty.";
                    return false;
                }
                message = "Backed up " + files + (files == 1 ? " file" : " files") + " (" + FormatSize(bytes) + ").";
                AppLog.Info("backup " + (g != null ? g.Name : "?") + ": " + files + " files");
                return true;
            }
            catch (Exception ex)
            {
                if (dest != null) { try { if (Directory.Exists(dest)) Directory.Delete(dest, true); } catch { } }
                message = "Backup failed: " + ex.Message;
                return false;
            }
        }

        public static bool Restore(Game g, string saveDir, out string message)
        {
            message = "";
            saveDir = LaunchConfig.ExpandPath(saveDir);
            if (string.IsNullOrEmpty(saveDir)) { message = "Choose a save folder first."; return false; }
            string latest = Latest(g);
            if (latest == null) { message = "No backups yet."; return false; }
            try
            {
                Directory.CreateDirectory(saveDir);
                int files = 0;
                foreach (string f in Directory.GetFiles(latest, "*", SearchOption.AllDirectories))
                {
                    string rel = f.Substring(latest.Length).TrimStart(Path.DirectorySeparatorChar);
                    string target = Path.Combine(saveDir, rel);
                    string parent = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                    File.Copy(f, target, true);
                    files++;
                }
                message = "Restored " + files + (files == 1 ? " file." : " files.");
                AppLog.Info("restore " + (g != null ? g.Name : "?") + ": " + files + " files");
                return true;
            }
            catch (Exception ex) { message = "Restore failed: " + ex.Message; return false; }
        }

        static void CountFiles(string dir, out int files, out long bytes)
        {
            files = 0; bytes = 0;
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    files++;
                    try { bytes += new FileInfo(f).Length; } catch { }
                }
            }
            catch { }
        }

        static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " bytes";
            if (bytes < 1024 * 1024) return string.Format(CultureInfo.InvariantCulture, "{0:0.#} KB", bytes / 1024.0);
            if (bytes < 1024L * 1024 * 1024) return string.Format(CultureInfo.InvariantCulture, "{0:0.#} MB", bytes / (1024.0 * 1024.0));
            return string.Format(CultureInfo.InvariantCulture, "{0:0.#} GB", bytes / (1024.0 * 1024.0 * 1024.0));
        }
    }
}
