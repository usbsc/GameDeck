using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GameDeck
{
    // ================= MODULE: scanner (game discovery) =================

    public class UninstallEntry
    {
        public string KeyName, DisplayName, InstallLocation, DisplayIcon, Publisher, UninstallString, ReleaseType, ParentKeyName;
        public int SystemComponent;
        public long EstimatedSizeKb;
    }

    public static class RegistryScanner
    {
        public static string ReadValueString(RegistryKey key, string name)
        {
            try { object v = key.GetValue(name); return v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture); }
            catch { return ""; }
        }

        public static string ReadRegistryString(RegistryHive hive, RegistryView view, string path, string name)
        {
            try
            {
                using (RegistryKey b = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey k = b.OpenSubKey(path))
                {
                    return k == null ? "" : ReadValueString(k, name);
                }
            }
            catch { return ""; }
        }

        public static List<UninstallEntry> GetUninstallEntries()
        {
            List<UninstallEntry> list = new List<UninstallEntry>();
            RegistryHive[] hives = new RegistryHive[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser };
            RegistryView[] views = new RegistryView[] { RegistryView.Registry64, RegistryView.Registry32 };
            string[] roots = new string[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" };
            foreach (RegistryHive hive in hives)
            {
                foreach (RegistryView view in views)
                {
                    try
                    {
                        using (RegistryKey b = RegistryKey.OpenBaseKey(hive, view))
                        {
                            foreach (string rp in roots)
                            {
                                using (RegistryKey root = b.OpenSubKey(rp))
                                {
                                    if (root == null) continue;
                                    foreach (string sub in root.GetSubKeyNames())
                                    {
                                        try
                                        {
                                            using (RegistryKey k = root.OpenSubKey(sub))
                                            {
                                                if (k == null) continue;
                                                UninstallEntry e = new UninstallEntry();
                                                e.KeyName = sub;
                                                e.DisplayName = ReadValueString(k, "DisplayName");
                                                e.InstallLocation = ReadValueString(k, "InstallLocation");
                                                e.DisplayIcon = ReadValueString(k, "DisplayIcon");
                                                e.Publisher = ReadValueString(k, "Publisher");
                                                e.UninstallString = ReadValueString(k, "UninstallString");
                                                e.ReleaseType = ReadValueString(k, "ReleaseType");
                                                e.ParentKeyName = ReadValueString(k, "ParentKeyName");
                                                int sc; int.TryParse(ReadValueString(k, "SystemComponent"), out sc); e.SystemComponent = sc;
                                                long kb; long.TryParse(ReadValueString(k, "EstimatedSize"), out kb); e.EstimatedSizeKb = kb;
                                                if (!string.IsNullOrWhiteSpace(e.DisplayName)) list.Add(e);
                                            }
                                        }
                                        catch { }
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                }
            }
            return list;
        }
    }

    public static class Classifier
    {
        public static string NormalizeTitle(string title)
        {
            if (string.IsNullOrEmpty(title)) return "";
            string s = title.Replace("\u2122", "").Replace("\u00AE", "").Replace("\u00A9", "");
            return Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]", "");
        }

        public static string Classify(string title)
        {
            string t = (title ?? "").ToLowerInvariant();
            if (t.Contains("counter-strike") || t.Contains("counter strike") || t.Contains("doom")) return "Shooter";
            if (t.Contains("battlefield") || t.Contains("war") || t.Contains("hell let loose") || t.Contains("squad") || t.Contains("arma")) return "Action";
            if (t.Contains("racing") || t.Contains("forza") || t.Contains("assetto")) return "Racing";
            if (t.Contains("civilization") || t.Contains("total war") || t.Contains("strategy")) return "Strategy";
            if (t.Contains("sim")) return "Simulation";
            return "Other";
        }
    }

    public static class Scanner
    {
        static readonly HashSet<string> SkipSteamAppIds = new HashSet<string>(new string[]
        {
            "228980", "1070560", "1391110", "1628350", "2180100", "1161040", "250820", "1887720", "1245040", "993090"
        });

        static readonly string[] NonGameKeywords = new string[] { "redistributable", "steamworks", "steam linux runtime", "steamvr", "steam vr", "proton", "unreal engine", "ue_", "twinmotion", "epic games launcher", "easy anti-cheat", "battleye", "anti-cheat", "runtime", "driver", "benchmark", "dedicated server", "soundtrack", "artbook", "art book", "season pass", "demo", " beta", "playtest", "editor", "roblox studio", "roblox player", "wallpaper engine", "geforce experience", "steam controller", "steam link", "microsoft edge", "7-zip", "winrar", "vlc media", "notepad", "firefox", "chrome", "obs studio" };

        static readonly string[] PublisherIgnore = new string[] { "microsoft", "intel", "nvidia", "amd", "realtek", "google", "mozilla", "github", "adobe", "oracle", "python", "node", "git", "microsoft corporation", "logitech", "razer", "corsair", "steelseries", "creative" };

        public static List<Game> ScanAll()
        {
            List<Game> all = new List<Game>();
            List<UninstallEntry> uninstall = RegistryScanner.GetUninstallEntries();
            try { all.AddRange(ScanSteam()); } catch (Exception ex) { AppLog.Info("scan steam: " + ex.Message); }
            try { all.AddRange(ScanEpic()); } catch (Exception ex) { AppLog.Info("scan epic: " + ex.Message); }
            try { all.AddRange(ScanGog()); } catch (Exception ex) { AppLog.Info("scan gog: " + ex.Message); }
            try { all.AddRange(ScanXbox()); } catch (Exception ex) { AppLog.Info("scan xbox: " + ex.Message); }
            try { all.AddRange(ScanRoblox()); } catch (Exception ex) { AppLog.Info("scan roblox: " + ex.Message); }
            try { all.AddRange(ScanUninstall(uninstall)); } catch (Exception ex) { AppLog.Info("scan uninstall: " + ex.Message); }
            return Deduplicate(all);
        }

        public static List<Game> Deduplicate(IEnumerable<Game> games)
        {
            List<Game> ordered = games.Where(g => g != null && !string.IsNullOrWhiteSpace(g.Name)).OrderBy(g => SourcePriority(g.Source)).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
            List<Game> result = new List<Game>();
            HashSet<string> dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> titles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Game game in ordered)
            {
                string dirKey = NormalizeDir(game.InstallDir);
                string titleKey = Classifier.NormalizeTitle(game.Name);
                if (dirKey.Length > 0 && dirs.Contains(dirKey)) continue;
                if (titleKey.Length > 0 && titles.Contains(titleKey)) continue;
                if (dirKey.Length > 0) dirs.Add(dirKey);
                if (titleKey.Length > 0) titles.Add(titleKey);
                result.Add(game);
            }
            return result;
        }

        static int SourcePriority(string source)
        {
            switch (source ?? "")
            {
                case "steam": return 1;
                case "epic": return 2;
                case "gog": return 3;
                case "xbox": return 4;
                case "roblox": return 5;
                case "ea": return 6;
                case "ubisoft": return 7;
                case "battlenet": return 8;
                case "local": return 10;
                default: return 20;
            }
        }

        static string NormalizeDir(string raw)
        {
            string d = (raw ?? "").Trim().Trim('"');
            if (d.Length == 0) return "";
            d = d.Replace('/', '\\');
            try { return Path.GetFullPath(d).TrimEnd('\\'); } catch { return d.TrimEnd('\\'); }
        }

        static string CleanTitle(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw.Trim();
            int idx = s.IndexOf(" (", StringComparison.Ordinal);
            if (idx > 2 && s.EndsWith(")", StringComparison.Ordinal)) s = s.Substring(0, idx).Trim();
            return s;
        }

        static string ReadVdfValue(string text, string key)
        {
            Match m = Regex.Match(text, "\"" + Regex.Escape(key) + "\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : "";
        }

        static string JsonField(string text, string name)
        {
            Match m = Regex.Match(text, "\"" + Regex.Escape(name) + "\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"");
            if (!m.Success) return "";
            string raw = m.Groups[1].Value;
            try { return Regex.Unescape(raw); } catch { return raw; }
        }

        public static bool IsPlausibleName(string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return false;
            string n = (" " + title.ToLowerInvariant()).Replace("  ", " ");
            foreach (string key in NonGameKeywords) if (n.IndexOf(key, StringComparison.Ordinal) >= 0) return false;
            return true;
        }

        static bool IsJunkExeName(string name)
        {
            string n = (name ?? "").ToLowerInvariant();
            string[] junk = new string[] { "unins", "uninstall", "setup", "install", "crash", "report", "redist", "vcredist", "dxsetup", "dotnet", "oalinst", "prereq", "easyanticheat", "battleye", "activate", "cleanup", "repair", "update", "helper", "service", "telemetry", "watchdog", "eac_", "_eac", "error", "dump", "capture", "overlay", "server", "dedicated", "editor", "sdk", "config" };
            foreach (string j in junk) if (n.IndexOf(j, StringComparison.Ordinal) >= 0) return true;
            if (n.StartsWith("gaijin_downloader", StringComparison.Ordinal)) return true;
            return false;
        }

        public static string FindGameExe(string dir, string title)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return "";
            string norm = Classifier.NormalizeTitle(title);
            if (norm == "counterstrike2" || norm == "counterstrike" || norm == "cs2")
            {
                string cs2 = Path.Combine(dir, @"game\bin\win64\cs2.exe");
                if (File.Exists(cs2)) return cs2;
            }
            List<string> folders = new List<string>();
            folders.Add(dir);
            folders.Add(Path.Combine(dir, "bin"));
            folders.Add(Path.Combine(dir, @"bin\x64"));
            folders.Add(Path.Combine(dir, @"bin\win64"));
            folders.Add(Path.Combine(dir, @"game\bin\win64"));
            folders.Add(Path.Combine(dir, "Binaries"));
            folders.Add(Path.Combine(dir, @"Binaries\Win64"));
            folders.Add(Path.Combine(dir, "x64"));
            folders.Add(Path.Combine(dir, "win64"));
            string best = "";
            double bestScore = -1000000.0;
            HashSet<string> seenFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string folder in folders)
            {
                if (!seenFolders.Add(folder) || !Directory.Exists(folder)) continue;
                string[] files;
                try { files = Directory.GetFiles(folder, "*.exe"); } catch { continue; }
                bool isRoot = string.Equals(folder, dir, StringComparison.OrdinalIgnoreCase);
                foreach (string file in files)
                {
                    string name = Path.GetFileNameWithoutExtension(file);
                    string lower = name.ToLowerInvariant();
                    if (IsJunkExeName(lower)) continue;
                    string cleaned = Regex.Replace(lower, "[^a-z0-9]", "");
                    double score = 0;
                    if (cleaned.Length > 0 && cleaned == norm) score += 1000;
                    else if (norm.Length >= 5 && cleaned.IndexOf(norm, StringComparison.Ordinal) >= 0) score += 600;
                    else if (cleaned.Length >= 4 && norm.IndexOf(cleaned, StringComparison.Ordinal) >= 0) score += 350;
                    if (isRoot) score += 120;
                    if (lower.IndexOf("launcher", StringComparison.Ordinal) >= 0) score -= 120;
                    if (lower.IndexOf("game", StringComparison.Ordinal) >= 0) score += 15;
                    try { long length = new FileInfo(file).Length; score += Math.Min(200.0, Math.Log10(length + 10.0) * 22.0); } catch { }
                    if (score > bestScore) { bestScore = score; best = file; }
                }
            }
            return best;
        }

        static Game Make(string id, string name, string source, string dir, string exe, string uri)
        {
            Game g = new Game();
            g.Id = id; g.Name = name; g.Source = source; g.InstallDir = dir; g.ExePath = exe; g.LaunchUri = uri;
            g.Category = Classifier.Classify(name);
            return g;
        }

        // ---- Steam: libraryfolders.vdf + appmanifest_*.acf ----
        static List<Game> ScanSteam()
        {
            List<Game> games = new List<Game>();
            HashSet<string> roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string steamPath = RegistryScanner.ReadRegistryString(RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Valve\Steam", "SteamPath");
            if (!string.IsNullOrEmpty(steamPath)) roots.Add(NormalizeDir(steamPath));
            string installPath = RegistryScanner.ReadRegistryString(RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Valve\Steam", "InstallPath");
            if (!string.IsNullOrEmpty(installPath)) roots.Add(NormalizeDir(installPath));
            installPath = RegistryScanner.ReadRegistryString(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Valve\Steam", "InstallPath");
            if (!string.IsNullOrEmpty(installPath)) roots.Add(NormalizeDir(installPath));
            roots.Add(NormalizeDir(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam")));
            roots.Add(NormalizeDir(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Steam")));
            foreach (string root in roots.ToList())
            {
                string vdf = Path.Combine(root, @"steamapps\libraryfolders.vdf");
                if (!File.Exists(vdf)) continue;
                try
                {
                    string text = File.ReadAllText(vdf);
                    foreach (Match m in Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\"", RegexOptions.Multiline))
                    {
                        string p = NormalizeDir(m.Groups[1].Value.Replace("\\\\", "\\"));
                        if (p.Length > 0) roots.Add(p);
                    }
                }
                catch { }
            }
            HashSet<string> seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string root in roots)
            {
                string apps = Path.Combine(root, "steamapps");
                if (!Directory.Exists(apps)) continue;
                string[] manifests;
                try { manifests = Directory.GetFiles(apps, "appmanifest_*.acf"); } catch { continue; }
                foreach (string manifest in manifests)
                {
                    try
                    {
                        Match idMatch = Regex.Match(Path.GetFileName(manifest), "appmanifest_(\\d+)\\.acf$");
                        if (!idMatch.Success) continue;
                        string appId = idMatch.Groups[1].Value;
                        if (SkipSteamAppIds.Contains(appId)) continue;
                        string text = File.ReadAllText(manifest);
                        string title = CleanTitle(ReadVdfValue(text, "name"));
                        if (!IsPlausibleName(title)) continue;
                        string folder = ReadVdfValue(text, "installdir");
                        if (string.IsNullOrEmpty(folder)) continue;
                        string dir = NormalizeDir(Path.Combine(apps, "common", folder));
                        if (!seenDirs.Add(dir) || !Directory.Exists(dir)) continue;
                        long size; long.TryParse(ReadVdfValue(text, "SizeOnDisk"), out size);
                        string exe = FindGameExe(dir, title);
                        Game g = Make("steam:" + appId, title, "steam", dir, exe, "steam://rungameid/" + appId);
                        g.SizeBytes = size; g.IconPath = exe;
                        games.Add(g);
                    }
                    catch { }
                }
            }
            return games;
        }

        // ---- Epic: registry Uninstall strings + manifests ----
        static List<Game> ScanEpic()
        {
            List<Game> games = new List<Game>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (UninstallEntry e in RegistryScanner.GetUninstallEntries())
            {
                if (string.IsNullOrEmpty(e.UninstallString) || e.UninstallString.IndexOf("com.epicgames.launcher://apps/", StringComparison.OrdinalIgnoreCase) < 0) continue;
                Match m = Regex.Match(e.UninstallString, "com\\.epicgames\\.launcher://apps/([^?\"\\s]+)", RegexOptions.IgnoreCase);
                if (!m.Success) continue;
                string title = CleanTitle(e.DisplayName);
                if (!IsPlausibleName(title)) continue;
                string appPath = m.Groups[1].Value.TrimEnd('/');
                string dir = NormalizeDir(e.InstallLocation);
                if ((dir.Length == 0 || !Directory.Exists(dir)) && !string.IsNullOrEmpty(e.DisplayIcon)) dir = NormalizeDir(Path.GetDirectoryName(e.DisplayIcon.Trim('"')));
                if (dir.Length == 0 || !Directory.Exists(dir)) continue;
                if (!seen.Add(dir)) continue;
                string exe = FindGameExe(dir, title);
                if (exe.Length == 0)
                {
                    try { string[] small = Directory.GetFiles(dir, "*Launch*.exe", SearchOption.TopDirectoryOnly); if (small.Length > 0) exe = small[0]; } catch { }
                }
                Game g = Make("epic:" + appPath, title, "epic", dir, exe, "com.epicgames.launcher://apps/" + appPath + "?action=launch&silent=true");
                g.IconPath = exe;
                games.Add(g);
            }
            string manifests = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
            if (Directory.Exists(manifests))
            {
                string[] files;
                try { files = Directory.GetFiles(manifests, "*.item"); } catch { files = new string[0]; }
                foreach (string file in files)
                {
                    try
                    {
                        string text = File.ReadAllText(file);
                        string title = CleanTitle(JsonField(text, "DisplayName"));
                        string dir = NormalizeDir(JsonField(text, "InstallLocation"));
                        if (!IsPlausibleName(title) || dir.Length == 0 || !Directory.Exists(dir)) continue;
                        if (!seen.Add(dir)) continue;
                        string relExe = JsonField(text, "LaunchExecutable").Replace('/', '\\').TrimStart('\\');
                        string fullExe = relExe.Length > 0 ? Path.Combine(dir, relExe) : "";
                        string exe = File.Exists(fullExe) ? fullExe : FindGameExe(dir, title);
                        if (exe.Length == 0) continue;
                        string appName = JsonField(text, "AppName");
                        bool useUri = !string.IsNullOrEmpty(appName);
                        Game g = Make("epic:" + (useUri ? appName : exe), title, "epic", dir, exe, useUri ? "com.epicgames.launcher://apps/" + appName + "?action=launch&silent=true" : null);
                        g.IconPath = exe;
                        games.Add(g);
                    }
                    catch { }
                }
            }
            return games;
        }

        // ---- GOG: registry ----
        static List<Game> ScanGog()
        {
            List<Game> games = new List<Game>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            RegistryView[] views = new RegistryView[] { RegistryView.Registry64, RegistryView.Registry32 };
            foreach (RegistryView view in views)
            {
                try
                {
                    using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (RegistryKey root = b.OpenSubKey(@"SOFTWARE\GOG.com\Games"))
                    {
                        if (root == null) continue;
                        foreach (string sub in root.GetSubKeyNames())
                        {
                            try
                            {
                                using (RegistryKey k = root.OpenSubKey(sub))
                                {
                                    if (k == null) continue;
                                    string title = CleanTitle(RegistryScanner.ReadValueString(k, "gameName"));
                                    string dir = NormalizeDir(RegistryScanner.ReadValueString(k, "path"));
                                    if (!IsPlausibleName(title) || dir.Length == 0 || !Directory.Exists(dir)) continue;
                                    if (!seen.Add(dir)) continue;
                                    string launchCommand = RegistryScanner.ReadValueString(k, "launchCommand");
                                    string launchParam = RegistryScanner.ReadValueString(k, "launchParam");
                                    string exe = FindGameExe(dir, title);
                                    string target = File.Exists(launchCommand) ? launchCommand : exe;
                                    if (string.IsNullOrEmpty(target)) continue;
                                    Game g = Make("gog:" + sub, title, "gog", dir, exe, null);
                                    g.ExePath = exe.Length > 0 ? exe : target;
                                    g.InstallDir = dir; g.IconPath = g.ExePath;
                                    games.Add(g);
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }
            return games;
        }

        // ---- Xbox / Game Pass: Apps registry ----
        static List<Game> ScanXbox()
        {
            List<Game> games = new List<Game>();
            try
            {
                using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Default))
                using (RegistryKey root = b.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Apps\RegisteredApps"))
                {
                    if (root == null) return games;
                    foreach (string sub in root.GetSubKeyNames())
                    {
                        foreach (string nested in root.GetSubKeyNames())
                        {
                            if (nested != sub) continue;
                            using (RegistryKey app = root.OpenSubKey(sub))
                            {
                                if (app == null) continue;
                                foreach (string pkg in app.GetSubKeyNames())
                                {
                                    using (RegistryKey k = app.OpenSubKey(pkg))
                                    {
                                        if (k == null) continue;
                                        string title = CleanTitle(RegistryScanner.ReadValueString(k, "Name"));
                                        string uri = RegistryScanner.ReadValueString(k, "Launch");
                                        if (!IsPlausibleName(title) || string.IsNullOrEmpty(uri)) continue;
                                        if (uri.IndexOf("shell:AppsFolder", StringComparison.OrdinalIgnoreCase) < 0) continue;
                                        if (title.IndexOf("Xbox", StringComparison.OrdinalIgnoreCase) >= 0 || title.IndexOf("Game Bar", StringComparison.OrdinalIgnoreCase) >= 0 || title.IndexOf("Office", StringComparison.OrdinalIgnoreCase) >= 0 || title.IndexOf("Store", StringComparison.OrdinalIgnoreCase) >= 0 || title.IndexOf("Photos", StringComparison.OrdinalIgnoreCase) >= 0 || title.IndexOf("Settings", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                                        if (uri.IndexOf("Windows.Store", StringComparison.OrdinalIgnoreCase) >= 0 || uri.IndexOf("Microsoft.Microsoft", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                                        Game g = Make("xbox:" + pkg, title, "xbox", "", "", uri);
                                        games.Add(g);
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            return games;
        }

        // ---- Roblox ----
        static List<Game> ScanRoblox()
        {
            List<Game> games = new List<Game>();
            string roblox = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox");
            if (!Directory.Exists(roblox)) return games;
            string[] versions = Directory.GetDirectories(roblox, "versions");
            if (versions.Length == 0) return games;
            string latest = "";
            foreach (string v in Directory.GetDirectories(versions[0], "Version*"))
            {
                string beta = Path.Combine(v, "RobloxPlayerBeta.exe");
                if (File.Exists(beta)) latest = beta;
            }
            if (latest.Length == 0) latest = Path.Combine(versions[0], "RobloxPlayerBeta.exe");
            if (!File.Exists(latest)) return games;
            Game g = Make("roblox", "Roblox", "roblox", versions[0], latest, null);
            g.IconPath = latest;
            games.Add(g);
            return games;
        }

        // ---- EA, Ubisoft, Battle.net and standalone games from the Uninstall keys ----
        static List<Game> ScanUninstall(List<UninstallEntry> uninstall)
        {
            List<Game> games = new List<Game>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (UninstallEntry e in uninstall)
            {
                try
                {
                    if (e.SystemComponent == 1 || !string.IsNullOrEmpty(e.ParentKeyName)) continue;
                    if (!string.IsNullOrEmpty(e.ReleaseType)) continue;
                    string dir = NormalizeDir(e.InstallLocation);
                    if (dir.Length == 0) dir = NormalizeDir(Path.GetDirectoryName((e.DisplayIcon ?? "").Trim('"')));
                    if (dir.Length == 0 || !Directory.Exists(dir)) continue;
                    if (dir.IndexOf("\\Windows\\", StringComparison.OrdinalIgnoreCase) >= 0 || dir.IndexOf("\\Microsoft\\", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    string title = CleanTitle(e.DisplayName);
                    if (!IsPlausibleName(title)) continue;
                    string source = "local";
                    string pub = e.Publisher ?? "";
                    if (pub.IndexOf("Electronic Arts", StringComparison.OrdinalIgnoreCase) >= 0 || dir.IndexOf("\\EA Games\\", StringComparison.OrdinalIgnoreCase) >= 0 || dir.IndexOf("\\Origin Games\\", StringComparison.OrdinalIgnoreCase) >= 0) source = "ea";
                    else if (pub.IndexOf("Ubisoft", StringComparison.OrdinalIgnoreCase) >= 0) source = "ubisoft";
                    else if (pub.IndexOf("Blizzard", StringComparison.OrdinalIgnoreCase) >= 0) source = "battlenet";
                    else if (pub.IndexOf("GOG", StringComparison.OrdinalIgnoreCase) >= 0) source = "gog";
                    else
                    {
                        bool pubIgnored = false;
                        foreach (string ig in PublisherIgnore) if (pub.IndexOf(ig, StringComparison.OrdinalIgnoreCase) >= 0) { pubIgnored = true; break; }
                        if (string.IsNullOrWhiteSpace(pub) || pubIgnored) continue;
                        string low = (e.UninstallString ?? "").ToLowerInvariant();
                        if (low.IndexOf("msiexec", StringComparison.Ordinal) >= 0) continue;
                        bool signal = Classifier.Classify(title) != "Other" || pub.IndexOf("Games", StringComparison.OrdinalIgnoreCase) >= 0 || pub.IndexOf("Entertainment", StringComparison.OrdinalIgnoreCase) >= 0 || pub.IndexOf("Interactive", StringComparison.OrdinalIgnoreCase) >= 0 || Regex.IsMatch(dir, @"(^|\\)Games?($|\\)", RegexOptions.IgnoreCase);
                        if (!signal) continue;
                    }
                    if (!seen.Add(dir)) continue;
                    string exe = FindGameExe(dir, title);
                    if (exe.Length == 0) continue;
                    Game g = Make("registry:" + e.KeyName, title, source, dir, exe, null);
                    g.IconPath = exe;
                    g.SizeBytes = e.EstimatedSizeKb > 0 ? e.EstimatedSizeKb * 1024L : 0;
                    games.Add(g);
                }
                catch { }
            }
            return games;
        }
    }

    // ================= MODULE: launcher =================

    public static class Launcher
    {
        public static string SteamExePath()
        {
            try
            {
                string p = RegistryScanner.ReadRegistryString(RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Valve\Steam", "SteamExe");
                if (!string.IsNullOrEmpty(p) && File.Exists(p)) return p;
                p = RegistryScanner.ReadRegistryString(RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Valve\Steam", "SteamPath");
                if (!string.IsNullOrEmpty(p))
                {
                    p = Path.Combine(Environment.ExpandEnvironmentVariables(p), "steam.exe");
                    if (File.Exists(p)) return p;
                }
                p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Steam\steam.exe");
                if (File.Exists(p)) return p;
                p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Steam\steam.exe");
                if (File.Exists(p)) return p;
            }
            catch { }
            return "";
        }

        static string Combine(string a, string b)
        {
            bool ha = !string.IsNullOrEmpty(a) && a.Trim().Length > 0;
            bool hb = !string.IsNullOrEmpty(b) && b.Trim().Length > 0;
            if (ha && hb) return a.Trim() + " " + b.Trim();
            return ha ? a.Trim() : (hb ? b.Trim() : "");
        }

        static string ModeArgs(string mode, System.Collections.Generic.Dictionary<string, string> env)
        {
            switch (mode ?? "")
            {
                case "windowed": return "-windowed";
                case "borderless": return "-popupwindow";
                case "fullscreen": return "-fullscreen";
                default: return "";
            }
        }

        // Starts the game. Returns the child process, or null when nothing was started.
        public static Process Start(Game g, GameProfile p, string defaultMode, string extraArgs)
        {
            if (g == null) return null;
            p = p ?? new GameProfile();
            string args = (extraArgs ?? "").Trim();
            string modeArgs = ModeArgs(defaultMode, null);
            string exe = p.CustomExe;
            if (string.IsNullOrEmpty(exe)) exe = g.ExePath;
            if (!string.IsNullOrEmpty(exe) && !File.Exists(exe)) exe = "";
            string workDir = !string.IsNullOrEmpty(p.WorkingDir) ? LaunchConfig.ExpandPath(p.WorkingDir) : (g.InstallDir ?? "");
            bool isUri = !string.IsNullOrEmpty(g.LaunchUri) && !(p.DirectExe && exe.Length > 0);
            ProcessStartInfo psi = new ProcessStartInfo();
            if (isUri)
            {
                psi.FileName = g.LaunchUri;
                psi.UseShellExecute = true;
            }
            else if (exe.Length > 0)
            {
                psi.FileName = exe;
                psi.UseShellExecute = false;
                psi.WorkingDirectory = workDir;
                psi.Arguments = Combine(Combine(modeArgs, args), "");
            }
            else
            {
                return null;
            }
            if (!string.IsNullOrEmpty(p.EnvVars))
            {
                foreach (KeyValuePair<string, string> kv in LaunchConfig.ParseEnv(p.EnvVars)) psi.EnvironmentVariables[kv.Key] = kv.Value;
            }
            Process child = Process.Start(psi);
            if (child != null)
            {
                try { child.Refresh(); } catch { }
                ProcessPriorityClass pr;
                if (LaunchConfig.TryParsePriority(p.Priority, out pr)) { try { child.PriorityClass = pr; } catch { } }
                IntPtr aff = LaunchConfig.ParseAffinity(p.Affinity);
                if (aff != IntPtr.Zero) { try { child.ProcessorAffinity = aff; } catch { } }
            }
            return child;
        }

        // Runs a pre-launch or post-exit command or .cmd/.bat/.ps1 script in the background.
        public static void RunHook(string command)
        {
            string cmd = (command ?? "").Trim();
            if (cmd.Length == 0) return;
            try
            {
                string low = cmd.ToLowerInvariant();
                if (low.EndsWith(".ps1", StringComparison.Ordinal) || low.EndsWith(".ps1\"", StringComparison.Ordinal))
                {
                    cmd = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"" + LaunchConfig.ExpandPath(cmd) + "\"";
                }
                else if (low.EndsWith(".cmd", StringComparison.Ordinal) || low.EndsWith(".bat", StringComparison.Ordinal) || low.EndsWith(".cmd\"", StringComparison.Ordinal) || low.EndsWith(".bat\"", StringComparison.Ordinal))
                {
                    cmd = "cmd.exe /c \"" + LaunchConfig.ExpandPath(cmd) + "\"";
                }
                else if (File.Exists(LaunchConfig.ExpandPath(cmd)))
                {
                    string f = LaunchConfig.ExpandPath(cmd);
                    if (!f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) cmd = "\"" + f + "\"";
                }
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c " + cmd);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden;
                Process.Start(psi);
            }
            catch (Exception ex) { AppLog.Info("hook error: " + ex.Message); }
        }
    }
}
