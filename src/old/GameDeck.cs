using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Drawing = System.Drawing;

namespace GameDeck
{
    [DataContract]
    public class Game
    {
        [DataMember] public string Id { get; set; }
        [DataMember] public string Title { get; set; }
        [DataMember] public string Platform { get; set; }
        [DataMember] public string Category { get; set; }
        [DataMember] public string InstallDir { get; set; }
        [DataMember] public string LaunchTarget { get; set; }
        [DataMember] public string LaunchArgs { get; set; }
        [DataMember] public bool IsUri { get; set; }
        [DataMember] public string Source { get; set; }
        [DataMember] public string IconPath { get; set; }
        [DataMember] public long SizeBytes { get; set; }

        private BitmapSource _icon;
        private bool _iconLoaded;

        public BitmapSource IconImage
        {
            get
            {
                if (!_iconLoaded)
                {
                    _icon = IconLoader.Load(IconPath, 36);
                    _iconLoaded = true;
                }
                return _icon;
            }
        }

        public string Initials { get { return Ui.Initials(Title); } }
        public string SizeText { get { return Ui.FormatSize(SizeBytes); } }

        public BitmapSource CoverImage
        {
            get { return ArtLoader.LoadCover(ArtLoader.KeyForGame(this)); }
        }

        public BitmapSource ArtBadge
        {
            get { return ArtLoader.LoadBadge(ArtLoader.KeyForGame(this)); }
        }
        public bool IsCustom { get { return string.Equals(Platform, "Custom", StringComparison.OrdinalIgnoreCase); } }

        // Per-game settings. Stored by game id in settings.json, not in the catalog or custom list.
        [IgnoreDataMember] public string LaunchMode { get; set; }
        [IgnoreDataMember] public string LaunchOptions { get; set; }
        [IgnoreDataMember] public LaunchPlan LastPlan { get; set; }
        [IgnoreDataMember] public string LastMode { get; set; }
    }

    public static class AppLog
    {
        public static readonly string DataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameDeck");
        public static readonly string CatalogPath = Path.Combine(DataDir, "catalog.json");
        public static readonly string CustomPath = Path.Combine(DataDir, "custom-games.json");
        public static readonly string SettingsPath = Path.Combine(DataDir, "settings.json");

        public static void Error(string context, Exception ex)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                    + " [" + context + "] " + ex + Environment.NewLine;
                File.AppendAllText(Path.Combine(DataDir, "error.log"), line, Encoding.UTF8);
            }
            catch { }
        }
    }

    [DataContract]
    public class AppSettings
    {
        [DataMember] public string Theme { get; set; }
        [DataMember] public string SortMode { get; set; }
        [DataMember] public bool ListLayout { get; set; }
        [DataMember] public string DefaultMode { get; set; }
        [DataMember] public string GlobalOptions { get; set; }
        [DataMember] public bool MinimizeToTray { get; set; }
        private bool _stretch;
        [DataMember(Name = "BorderlessStretch")] public bool BorderlessStretch { get { return _stretch; } set { _stretch = value; StretchChosen = true; } }
        [DataMember] public Dictionary<string, string> GameModes { get; set; }
        [DataMember] public Dictionary<string, string> GameOptions { get; set; }
        // Not saved: tells Load that the file had no BorderlessStretch value, so the default (on) is used.
        [IgnoreDataMember] public bool StretchChosen;

        public static AppSettings Load(string path)
        {
            AppSettings s = null;
            try
            {
                if (File.Exists(path))
                {
                    using (FileStream fs = File.OpenRead(path))
                    {
                        DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(AppSettings));
                        s = ser.ReadObject(fs) as AppSettings;
                    }
                }
            }
            catch (Exception ex) { AppLog.Error("read settings", ex); }
            if (s == null) s = new AppSettings();
            // An old settings file has no BorderlessStretch value: turn the stretch on for the first run.
            if (!s.StretchChosen) s.BorderlessStretch = true;
            if (s.Theme != "light" && s.Theme != "dark") s.Theme = "dark";
            if (s.SortMode != "name" && s.SortMode != "size" && s.SortMode != "provider" && s.SortMode != "recent") s.SortMode = "category";
            if (s.DefaultMode == null) s.DefaultMode = "default";
            if (s.GlobalOptions == null) s.GlobalOptions = "";
            if (s.GameModes == null) s.GameModes = new Dictionary<string, string>();
            if (s.GameOptions == null) s.GameOptions = new Dictionary<string, string>();
            return s;
        }

        public void Save(string path)
        {
            string temp = path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (MemoryStream ms = new MemoryStream())
                {
                    DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(AppSettings));
                    ser.WriteObject(ms, this);
                    File.WriteAllBytes(temp, ms.ToArray());
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            catch (Exception ex)
            {
                AppLog.Error("write settings", ex);
                try { if (File.Exists(temp)) { File.Copy(temp, path, true); File.Delete(temp); } } catch { }
            }
        }
    }

    public class GridRow
    {
        public List<Game> Items = new List<Game>();
        public List<double> Widths = new List<double>();
        public double Width;
    }

    public class GridPlan
    {
        public List<GridRow> Rows = new List<GridRow>();
        public int Columns;
    }

    // Fits cards into rows from left to right. The plan is pure math, so a window resize only moves cards. It builds no new cards.
    public static class CardLayout
    {
        public const double CardWidth = 320;
        public const double RowGap = 20;

        public static GridPlan Plan(int count, double availableWidth, bool list)
        {
            double w = Math.Max(CardWidth + RowGap, availableWidth - RowGap);
            int columns = list ? 1 : Math.Max(1, (int)(w / (CardWidth + RowGap)));
            if (!list && columns > count) columns = Math.Max(1, count);
            GridPlan plan = new GridPlan();
            plan.Columns = columns;
            double stair = 290.0 / Math.Max(1, columns - 1);
            double lastWidth = columns <= 1 ? CardWidth : Math.Min(CardWidth, Math.Max(190.0, w - (columns - 1) * (CardWidth + RowGap)));
            for (int start = 0; start < count; start += columns)
            {
                GridRow row = new GridRow();
                int n = Math.Min(columns, count - start);
                for (int i = 0; i < n; i++)
                {
                    row.Items.Add(null);
                    if (list) row.Widths.Add(w - RowGap);
                    else if (n == columns && i == columns - 1) row.Widths.Add(lastWidth);
                    else row.Widths.Add(CardWidth);
                }
                row.Width = w;
                plan.Rows.Add(row);
            }
            return plan;
        }
    }

    public static class IconLoader
    {
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool DestroyIcon(IntPtr handle);

        public static BitmapSource Load(string path, int size)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            try
            {
                string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".ico" || ext == ".exe")
                {
                    Drawing.Icon icon = null;
                    try
                    {
                        icon = ext == ".ico"
                            ? new Drawing.Icon(path, size, size)
                            : Drawing.Icon.ExtractAssociatedIcon(path);
                        if (icon == null) return null;
                        BitmapSource source = Imaging.CreateBitmapSourceFromHIcon(
                            icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        source.Freeze();
                        return source;
                    }
                    finally
                    {
                        if (icon != null)
                        {
                            IntPtr handle = icon.Handle;
                            icon.Dispose();
                            DestroyIcon(handle);
                        }
                    }
                }
                if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp")
                {
                    BitmapImage image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.UriSource = new Uri(path, UriKind.Absolute);
                    image.DecodePixelWidth = size * 2;
                    image.EndInit();
                    image.Freeze();
                    return image;
                }
            }
            catch { }
            return null;
        }
    }

    public static class ArtLoader
    {
        private static readonly Dictionary<string, BitmapSource> Cache = new Dictionary<string, BitmapSource>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> KnownKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        static ArtLoader()
        {
            KnownKeys["hellletloose"] = "steam-686810";
            KnownKeys["roblox"] = "roblox";
        }

        public static string KeyForGame(Game game)
        {
            return KeyFor(game == null ? null : game.Id, game == null ? null : game.Title);
        }

        // GameDeck-domain keys: steam-<appid> for Steam and Epic copies of Steam games, roblox, or nothing.
        public static string KeyFor(string id, string title)
        {
            if (!string.IsNullOrEmpty(id))
            {
                if (id.StartsWith("steam:", StringComparison.OrdinalIgnoreCase))
                    return "steam-" + id.Substring(6).Trim();
                if (id.StartsWith("roblox:", StringComparison.OrdinalIgnoreCase)) return "roblox";
            }
            string norm = Classifier.NormalizeTitle(title ?? "");
            string key;
            if (norm.Length > 0 && KnownKeys.TryGetValue(norm, out key)) return key;
            return null;
        }

        private static BitmapSource Get(string resourceName)
        {
            lock (Cache)
            {
                BitmapSource cached;
                if (Cache.TryGetValue(resourceName, out cached)) return cached;
                BitmapSource loaded = null;
                try
                {
                    using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
                    {
                        if (stream != null)
                        {
                            BitmapImage image = new BitmapImage();
                            image.BeginInit();
                            image.CacheOption = BitmapCacheOption.OnLoad;
                            image.StreamSource = stream;
                            image.EndInit();
                            image.Freeze();
                            loaded = image;
                        }
                    }
                }
                catch { loaded = null; }
                Cache[resourceName] = loaded;
                return loaded;
            }
        }

        public static BitmapSource LoadCover(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            return Get("covers/" + key + ".jpg");
        }

        public static BitmapSource LoadBadge(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            BitmapSource badge = Get("icons/" + key + ".png");
            if (badge == null && key.StartsWith("steam-", StringComparison.OrdinalIgnoreCase))
                badge = Get("icons/epic-" + key.Substring(6) + ".png");
            return badge;
        }
    }

    public static class Ui
    {
        private static readonly Dictionary<string, Color> ColorCache = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, SolidColorBrush> BrushCache = new Dictionary<string, SolidColorBrush>(StringComparer.OrdinalIgnoreCase);
        private static readonly object Sync = new object();

        public static Color Hex(string hex)
        {
            lock (Sync)
            {
                Color color;
                if (ColorCache.TryGetValue(hex, out color)) return color;
                color = (Color)ColorConverter.ConvertFromString(hex);
                ColorCache[hex] = color;
                return color;
            }
        }

        public static SolidColorBrush Brush(string hex)
        {
            lock (Sync)
            {
                SolidColorBrush brush;
                if (BrushCache.TryGetValue(hex, out brush)) return brush;
                brush = new SolidColorBrush(Hex(hex));
                brush.Freeze();
                BrushCache[hex] = brush;
                return brush;
            }
        }

        public static SolidColorBrush BrushAlpha(Color color, byte alpha)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
            brush.Freeze();
            return brush;
        }

        public static Color PlatformColor(string platform)
        {
            switch (platform ?? "")
            {
                case "Steam": return Hex("#66C0F4");
                case "Epic": return Hex("#C7D0DC");
                case "EA": return Hex("#FF6A5C");
                case "Roblox": return Hex("#FF5A66");
                case "GOG": return Hex("#B58CFF");
                case "Ubisoft": return Hex("#5AA9FF");
                case "Battle.net": return Hex("#56A8FF");
                case "Xbox": return Hex("#6CCB5F");
                case "Riot": return Hex("#FF5A66");
                case "Custom": return Hex("#35D0BA");
                default: return Hex("#E0A96D");
            }
        }

        public static Color CategoryColor(string category)
        {
            switch (category ?? "")
            {
                case "Shooter": return Hex("#5CC8FF");
                case "Action": return Hex("#FF8A5B");
                case "RPG": return Hex("#B58CFF");
                case "Strategy": return Hex("#6FB7FF");
                case "Simulation": return Hex("#5ED6B3");
                case "Racing": return Hex("#FFB35C");
                case "Sports": return Hex("#6BD68B");
                case "Adventure": return Hex("#8FB5E8");
                case "Horror": return Hex("#F06A8B");
                case "Casual": return Hex("#FFD166");
                case "MMO": return Hex("#9BA5FF");
                default: return Hex("#A5B1C2");
            }
        }

        public static Brush CoverBrush(string category)
        {
            switch (category ?? "")
            {
                case "Shooter": return Gradient("#183846", "#0C1922");
                case "Action": return Gradient("#45271F", "#1D0F0C");
                case "RPG": return Gradient("#35274C", "#150F20");
                case "Strategy": return Gradient("#213747", "#0E1A24");
                case "Simulation": return Gradient("#1D3A33", "#0D1C1A");
                case "Racing": return Gradient("#47321E", "#1C130C");
                case "Sports": return Gradient("#1D3C29", "#0D1D14");
                case "Adventure": return Gradient("#2B374C", "#111720");
                case "Horror": return Gradient("#3C1D28", "#160B11");
                case "Casual": return Gradient("#463717", "#1E170A");
                case "MMO": return Gradient("#2A2D54", "#111226");
                default: return Gradient("#2A303A", "#13171D");
            }
        }

        private static Brush Gradient(string top, string bottom)
        {
            LinearGradientBrush brush = new LinearGradientBrush();
            brush.StartPoint = new Point(0, 0);
            brush.EndPoint = new Point(1, 1);
            brush.GradientStops.Add(new GradientStop(Hex(top), 0));
            brush.GradientStops.Add(new GradientStop(Hex(bottom), 1));
            brush.Freeze();
            return brush;
        }

        public static string Initials(string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return "?";
            string[] parts = Regex.Split(title.Trim(), @"[^A-Za-z0-9]+")
                .Where(p => p.Length > 0).ToArray();
            if (parts.Length == 0) return title.Substring(0, 1).ToUpperInvariant();
            if (parts.Length == 1)
                return parts[0].Length >= 2 ? parts[0].Substring(0, 2).ToUpperInvariant() : parts[0].ToUpperInvariant();
            string[] small = new string[] { "of", "the", "a", "an", "and", "in", "to", "for" };
            List<string> main = parts.Where(p => !small.Contains(p.ToLowerInvariant())).ToList();
            if (main.Count == 0) main = parts.ToList();
            string first = main[0];
            string second = main.Count > 1 ? main[1] : "";
            string result = first.Substring(0, 1) + (second.Length > 0 ? second.Substring(0, 1) : "");
            return result.ToUpperInvariant();
        }

        public static string FormatSize(long bytes)
        {
            if (bytes <= 0) return "";
            double gb = bytes / 1073741824.0;
            if (gb >= 1.0) return string.Format(CultureInfo.InvariantCulture, "{0:0.#} GB", gb);
            double mb = bytes / 1048576.0;
            if (mb >= 1.0) return string.Format(CultureInfo.InvariantCulture, "{0:0} MB", mb);
            return "";
        }
    }

    public static class Classifier
    {
        public static readonly string[] Categories = new string[]
        {
            "Shooter", "Action", "RPG", "Strategy", "Simulation", "Racing",
            "Sports", "Adventure", "Horror", "Casual", "MMO", "Other"
        };

        private static readonly string[] ExplicitTitles = new string[]
        {
            "counterstrike", "cs2", "battlefield1", "hellletloose", "warthunder", "worldofwarships", "roblox"
        };
        private static readonly string[] ExplicitCategories = new string[]
        {
            "Shooter", "Shooter", "Shooter", "Shooter", "Simulation", "Strategy", "Casual"
        };

        private class Rule
        {
            public string Category;
            public string[] Keys;
            public Rule(string category, params string[] keys) { Category = category; Keys = keys; }
        }

        private static readonly Rule[] Rules = new Rule[]
        {
            new Rule("MMO", "world of warcraft", "final fantasy xiv", "final fantasy 14", "elder scrolls online",
                "runescape", "guild wars", "black desert", "new world", "lost ark", "eve online", "warframe",
                "old republic", "swtor", "throne and liberty", "albion online"),
            new Rule("Shooter", "counter-strike", "counter strike", "csgo", "cs2", "valorant", "call of duty",
                "modern warfare", "battlefield", "hell let loose", "rainbow six", "rainbow 6", "overwatch",
                "apex legends", "pubg", "fortnite", "destiny 2", "halo", "doom", "wolfenstein", "titanfall",
                "crysis", "far cry", "borderlands", "left 4 dead", "left4dead", "payday", "insurgency", "squad",
                "escape from tarkov", "tarkov", "hunt showdown", "team fortress", "teamfortress", "half-life",
                "halflife", "portal", "s.t.a.l.k.e.r", "stalker", "killing floor", "deep rock galactic",
                "darktide", "planetside", "splitgate", "xdefiant", "battlebit", "arma", "dayz", "the finals",
                "tom clancys", "crossfire", "standoff 2", "critical ops", "paintball", "super people"),
            new Rule("Racing", "forza", "need for speed", "gran turismo", "assetto", "dirt", "project cars",
                "beamng", "trackmania", "automobilista", "iracing", "racing", "rally", "kart", "wreckfest",
                "test drive", "the crew", "art of rally", "f1 20", "f1 21", "f1 22", "f1 23", "f1 24", "f1 25",
                "motogp", "ride 4", "ride 5", "snowrunner", "expeditions", "le mans", "nascar"),
            new Rule("Sports", "ea sports fc", "fifa", "nba 2k", "nba2k", "nba live", "madden", "mlb", "nhl",
                "efootball", "pro evolution soccer", "rocket league", "ufc", "wwe", "cricket", "football manager",
                "tennis", "golf", "pga tour", "topspin", "skate", "tony hawk", "rugby", "handball", "volleyball",
                "wrestling", "boxing", "pickleball", "table tennis"),
            new Rule("Horror", "resident evil", "silent hill", "outlast", "amnesia", "alien isolation", "dead space",
                "layers of fear", "phasmophobia", "lethal company", "fnaf", "five nights", "until dawn", "the quarry",
                "evil within", "soma", "granny", "poppy playtime", "backrooms", "visage", "little nightmares",
                "bendy", "devour", "horror", "fears to fathom", "dark pictures", "blair witch", "madison",
                "mortuary assistant", "amnesia", "signalis", "crow country", "mouthwashing"),
            new Rule("Strategy", "world of warships", "civilization", "age of empires", "total war", "starcraft",
                "warcraft", "command and conquer", "crusader kings", "europa universalis", "hearts of iron",
                "stellaris", "xcom", "anno", "frostpunk", "company of heroes", "wargame", "warhammer", "dawn of war",
                "age of mythology", "rise of nations", "stronghold", "tropico", "surviving mars", "endless legend",
                "northgard", "against the storm", "manor lords", "they are billions", "clash of clans", "clash royale",
                "bloons td", "plants vs zombies", "kingdom rush", "chess", "war thunder", "panzer", "victoria 3",
                "imperator", "homeworld", "battlefleet", "mechanicus", "dune spice wars", "sins of a solar empire",
                "wargroove", "into the breach", "advance wars", "fire emblem"),
            new Rule("Simulation", "war thunder", "flight simulator", "microsoft flight", "euro truck",
                "american truck", "farming simulator", "cities skylines", "the sims", "sims 4", "planet coaster",
                "planet zoo", "kerbal", "house flipper", "powerwash", "car mechanic", "dcs", "elite dangerous",
                "star citizen", "satisfactory", "factorio", "oxygen not included", "rimworld", "simulator",
                "bus driver", "train sim", "farming", "surgeon simulator", "goat simulator", "supermarket",
                "pc building", "simcity", "sim city", "two point", "prison architect", "oxygen",
                "jurassic world evolution", "transport fever", "workers and resources", "captain of industry",
                "medieval dynasty", "fishing planet", "russian fishing", "hunter call of the wild", "the hunter",
                "way of the hunter"),
            new Rule("RPG", "elden ring", "witcher", "cyberpunk", "skyrim", "fallout", "baldur's gate", "baldurs gate",
                "divinity", "final fantasy", "dragon age", "mass effect", "persona", "diablo", "path of exile",
                "kingdom come", "hogwarts", "starfield", "monster hunter", "dark souls", "nier", "octopath",
                "undertale", "deltarune", "genshin", "honkai", "wuthering waves", "tower of fantasy", "dragon's dogma",
                "avowed", "outer worlds", "disco elysium", "pillars of eternity", "kingdom hearts", "dragon quest",
                "tales of", "xenoblade", "pokemon", "digimon", "clair obscur", "lies of p", "black myth", "wo long",
                "nioh", "greedfall", "elex", "risen", "gothic", "mount and blade", "kenshi", "v rising", "oblivion",
                "morrowind", "new vegas", "breath of fire", "chrono trigger", "trails of", "ys ", "ni no kuni",
                "sea of stars", "chained echoes", "bug fables", "crosscode", "eastward", "terranigma"),
            new Rule("Casual", "roblox", "minecraft", "among us", "fall guys", "stardew valley", "animal crossing",
                "terraria", "candy crush", "bejeweled", "peggle", "zuma", "it takes two", "moving out", "human fall flat",
                "untitled goose", "golf with your friends", "jackbox", "pummel party", "garry's mod", "brawlhalla",
                "brawl stars", "party animals", "pico park", "chained together", "only up", "getting over it",
                "buckshot roulette", "content warning", "mario party", "tetris", "sudoku", "solitaire", "uno",
                "monopoly", "trivia", "crossword", "mahjong", "bingo", "minesweeper", "fruit ninja", "angry birds",
                "cut the rope", "wordscapes", "wordle", "drawful", "quiplash", "geonator", "lego", "overcooked",
                "a little to the left", "unpacking", "cozy grove", "palia", "disney dreamlight", "hello neighbor",
                "gang beasts", "stick fight", "castle crashers", "battleblock", "ultimate chicken horse",
                "move or die", "duck game", "tricky towers", "puyo puyo", "super bomberman", "mario tennis"),
            new Rule("Adventure", "tomb raider", "uncharted", "assassin's creed", "zelda", "ori and the", "hollow knight",
                "life is strange", "telltale", "walking dead", "plague tale", "a way out", "stray", "firewatch",
                "outer wilds", "subnautica", "no man's sky", "jedi fallen order", "jedi survivor", "last of us",
                "death stranding", "sea of thieves", "sable", "journey", "abzu", "limbo", "a short hike",
                "dave the diver", "spiritfarer", "ace attorney", "sherlock", "danganronpa", "outer wilds",
                "return of the obra dinn", "myst", "riven", "kentucky route zero", "oxenfree", "gone home",
                "what remains of edith finch", "edith finch", "little miss fortune", "the wolf among us", "batman",
                "minecraft dungeons", "lego star wars", "lego harry potter", "lego batman", "lego marvel"),
            new Rule("Action", "grand theft auto", "gta", "red dead", "arkham", "spider-man", "spiderman", "god of war",
                "devil may cry", "bayonetta", "metal gear", "just cause", "saints row", "sleeping dogs", "watch dogs",
                "hitman", "sekiro", "ghost of tsushima", "horizon zero dawn", "horizon forbidden west", "control",
                "dying light", "dead island", "mirror's edge", "prototype", "infamous", "mortal kombat",
                "street fighter", "tekken", "smash bros", "naraka", "armored core", "ghostrunner", "ghostwire",
                "hi-fi rush", "yakuza", "like a dragon", "prince of persia", "crash bandicoot", "spyro", "sonic",
                "rayman", "cuphead", "celeste", "dead cells", "hades", "risk of rain", "vampire survivors", "broforce",
                "katana zero", "hotline miami", "sifu", "returnal", "stellar blade", "nioh", "rise of the tomb",
                "shadow of the tomb", "uncharted", "inFamous", "mad max", "middle-earth", "shadow of war",
                "shadow of mordor", "darksiders", "vanquish", "metal slug", "contra", "castlevania", "megaman")
        };

        public static string NormalizeTitle(string title)
        {
            if (string.IsNullOrEmpty(title)) return "";
            return Regex.Replace(title.ToLowerInvariant(), @"[^a-z0-9]+", "");
        }

        public static string Classify(string title)
        {
            string norm = NormalizeTitle(title);
            if (norm.Length == 0) return "Other";
            for (int i = 0; i < ExplicitTitles.Length; i++)
            {
                if (norm.IndexOf(ExplicitTitles[i], StringComparison.Ordinal) >= 0) return ExplicitCategories[i];
            }
            for (int r = 0; r < Rules.Length; r++)
            {
                Rule rule = Rules[r];
                for (int k = 0; k < rule.Keys.Length; k++)
                {
                    string key = NormalizeTitle(rule.Keys[k]);
                    if (key.Length > 0 && norm.IndexOf(key, StringComparison.Ordinal) >= 0) return rule.Category;
                }
            }
            return "Other";
        }

        public static int Rank(string category)
        {
            for (int i = 0; i < Categories.Length; i++)
            {
                if (string.Equals(Categories[i], category, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return Categories.Length - 1;
        }
    }

    public class UninstallEntry
    {
        public string KeyName { get; set; }
        public string DisplayName { get; set; }
        public string Publisher { get; set; }
        public string InstallLocation { get; set; }
        public string DisplayIcon { get; set; }
        public string UninstallString { get; set; }
        public string ParentKeyName { get; set; }
        public string ReleaseType { get; set; }
        public long EstimatedSizeKb { get; set; }
        public int SystemComponent { get; set; }
    }

    public static class RegistryScanner
    {
        private const string UninstallRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

        public static List<UninstallEntry> GetUninstallEntries()
        {
            List<UninstallEntry> list = new List<UninstallEntry>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AddHive(list, seen, RegistryHive.LocalMachine, RegistryView.Registry64);
            AddHive(list, seen, RegistryHive.LocalMachine, RegistryView.Registry32);
            AddHive(list, seen, RegistryHive.CurrentUser, RegistryView.Registry64);
            AddHive(list, seen, RegistryHive.CurrentUser, RegistryView.Registry32);
            return list;
        }

        private static void AddHive(List<UninstallEntry> list, HashSet<string> seen, RegistryHive hive, RegistryView view)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey root = baseKey.OpenSubKey(UninstallRoot))
                {
                    if (root == null) return;
                    foreach (string subName in root.GetSubKeyNames())
                    {
                        try
                        {
                            using (RegistryKey key = root.OpenSubKey(subName))
                            {
                                if (key == null) continue;
                                UninstallEntry entry = ReadEntry(key, subName);
                                if (entry == null || string.IsNullOrWhiteSpace(entry.DisplayName)) continue;
                                string id = (entry.DisplayName.Trim() + "|" + (entry.InstallLocation ?? "").Trim()).ToLowerInvariant();
                                if (!seen.Add(id)) continue;
                                list.Add(entry);
                            }
                        }
                        catch { }
                    }
                }
            }
            catch (Exception ex) { AppLog.Error("uninstall registry", ex); }
        }

        private static UninstallEntry ReadEntry(RegistryKey key, string subName)
        {
            UninstallEntry entry = new UninstallEntry();
            entry.KeyName = subName;
            entry.DisplayName = ReadValueString(key, "DisplayName");
            entry.Publisher = ReadValueString(key, "Publisher");
            entry.InstallLocation = ReadValueString(key, "InstallLocation");
            entry.DisplayIcon = ReadValueString(key, "DisplayIcon");
            entry.UninstallString = ReadValueString(key, "UninstallString");
            entry.ParentKeyName = ReadValueString(key, "ParentKeyName");
            entry.ReleaseType = ReadValueString(key, "ReleaseType");
            entry.SystemComponent = ReadValueInt(key, "SystemComponent");
            entry.EstimatedSizeKb = ReadValueLong(key, "EstimatedSize");
            return entry;
        }

        public static string ReadValueString(RegistryKey key, string name)
        {
            try
            {
                object value = key.GetValue(name);
                if (value == null) return "";
                return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
            }
            catch { return ""; }
        }

        private static int ReadValueInt(RegistryKey key, string name)
        {
            try
            {
                object value = key.GetValue(name);
                if (value == null) return 0;
                return Convert.ToInt32(value, CultureInfo.InvariantCulture);
            }
            catch { return 0; }
        }

        private static long ReadValueLong(RegistryKey key, string name)
        {
            try
            {
                object value = key.GetValue(name);
                if (value == null) return 0;
                return Convert.ToInt64(value, CultureInfo.InvariantCulture);
            }
            catch { return 0; }
        }

        public static string ReadRegistryString(RegistryHive hive, RegistryView view, string subKey, string valueName)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey key = baseKey.OpenSubKey(subKey))
                {
                    if (key == null) return "";
                    return ReadValueString(key, valueName);
                }
            }
            catch { return ""; }
        }
    }

    public static class Scanner
    {
        private class ScanStep
        {
            public string Name;
            public Func<List<UninstallEntry>, List<Game>> Run;
            public ScanStep(string name, Func<List<UninstallEntry>, List<Game>> run) { Name = name; Run = run; }
        }

        private static readonly HashSet<string> SkipSteamAppIds = new HashSet<string>(new string[]
        {
            "228980", "1070560", "1391110", "1628350", "2180100", "1161040", "250820", "1887720", "1245040", "993090"
        });

        private static readonly string[] NonGameKeywords = new string[]
        {
            "redistributable", "steamworks", "steam linux runtime", "steamvr", "steam vr", "proton", "twinmotion",
            "unreal engine", "ue_", "epic games launcher", "epic online services", "easy anti-cheat", "easyanticheat",
            "battleye", "anti-cheat", "anticheat", "launcher", "runtime", " sdk", "driver", "benchmark",
            "dedicated server", "server", "soundtrack", "artbook", "art book", "season pass", "expansion pass",
            "upgrade", "demo", " beta", "playtest", "editor", "toolkit", "mod kit", "creation kit",
            "roblox studio", "roblox player", "ea app", "ea desktop", "origin", "ea anticheat", "ubisoft connect",
            "uplay", "gog galaxy", "battle.net", "riot client", "riot vanguard", "rockstar games launcher",
            "xbox app", "xbox game pass", "wallpaper engine", "geforce experience", "nvidia app", "visual studio",
            "steam controller", "steam link", "steam cloud", "steam overlay", "steam audio", "steam video",
            "discord", "slack", "spotify", "obs studio", "streamlabs", "7-zip", "winrar", "vlc media", "notepad",
            "sharex", "qbittorrent", "utorrent", "bitwarden", "keepass", "firefox", "chrome", "brave browser",
            "vscode", "vs code", "sublime text", "postman", "ollama", "lm studio", "spotless", "itunes", "telegram",
            "whatsapp", "skype", "dropbox", "onedrive", "google drive", "teamviewer", "anydesk", "filezilla",
            "wireshark", "virtualbox", "vmware", "bluestacks", "microsoft edge"
        };

        public static List<Game> ScanAll(Action<string> progress)
        {
            List<Game> all = new List<Game>();
            List<UninstallEntry> uninstall = RegistryScanner.GetUninstallEntries();
            ScanStep[] steps = new ScanStep[]
            {
                new ScanStep("Steam", ScanSteam),
                new ScanStep("Epic", ScanEpic),
                new ScanStep("GOG", ScanGog),
                new ScanStep("EA", ScanEa),
                new ScanStep("Ubisoft", ScanUbisoft),
                new ScanStep("Battle.net", ScanBattleNet),
                new ScanStep("Roblox", ScanRoblox),
                new ScanStep("Xbox", ScanXbox),
                new ScanStep("Riot", ScanRiot),
                new ScanStep("Standalone", ScanStandalone)
            };
            foreach (ScanStep step in steps)
            {
                try
                {
                    if (progress != null) progress(step.Name);
                    List<Game> found = step.Run(uninstall);
                    if (found != null) all.AddRange(found);
                }
                catch (Exception ex) { AppLog.Error("scan " + step.Name, ex); }
            }
            return all;
        }

        public static List<Game> Deduplicate(IEnumerable<Game> games)
        {
            List<Game> ordered = games.Where(g => g != null && !string.IsNullOrWhiteSpace(g.Title))
                .OrderBy(g => SourcePriority(g.Platform)).ThenBy(g => g.Title, StringComparer.OrdinalIgnoreCase).ToList();
            List<Game> result = new List<Game>();
            HashSet<string> dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> titles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Game game in ordered)
            {
                string dirKey = NormalizeDir(game.InstallDir);
                string titleKey = Classifier.NormalizeTitle(game.Title);
                if (dirKey.Length > 0 && dirs.Contains(dirKey)) continue;
                if (titleKey.Length > 0 && titles.Contains(titleKey)) continue;
                if (dirKey.Length > 0) dirs.Add(dirKey);
                if (titleKey.Length > 0) titles.Add(titleKey);
                result.Add(game);
            }
            return result;
        }

        private static int SourcePriority(string platform)
        {
            switch (platform ?? "")
            {
                case "Steam": return 1;
                case "Epic": return 2;
                case "GOG": return 3;
                case "EA": return 4;
                case "Ubisoft": return 5;
                case "Battle.net": return 6;
                case "Roblox": return 7;
                case "Xbox": return 8;
                case "Riot": return 9;
                case "Standalone": return 10;
                case "Custom": return 11;
                default: return 20;
            }
        }

        public class PlatformCount
        {
            public string Name;
            public int Count;
        }

        public static List<PlatformCount> PlatformList(IEnumerable<Game> games)
        {
            List<PlatformCount> list = new List<PlatformCount>();
            IEnumerable<IGrouping<string, Game>> groups = (games ?? new List<Game>()).Where(g => g != null)
                .GroupBy(g => g.Platform ?? "").Where(grp => grp.Key.Length > 0);
            foreach (IGrouping<string, Game> grp in groups)
            {
                list.Add(new PlatformCount { Name = grp.Key, Count = grp.Count() });
            }
            return list.OrderBy(p => PlatformRank(p.Name)).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static int PlatformRank(string platform)
        {
            switch (platform ?? "")
            {
                case "Steam": return 1;
                case "Epic": return 2;
                case "EA": return 3;
                case "Ubisoft": return 4;
                case "GOG": return 5;
                case "Battle.net": return 6;
                case "Xbox": return 7;
                case "Riot": return 8;
                case "Roblox": return 9;
                case "Standalone": return 10;
                case "Custom": return 11;
                default: return 20;
            }
        }

        // ---- shared helpers ----

        private static string NormalizeDir(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return "";
            string d = Environment.ExpandEnvironmentVariables(dir.Trim().Trim('"'));
            try { d = Path.GetFullPath(d); } catch { }
            d = d.Replace('/', '\\');
            return d.TrimEnd('\\');
        }

        private static string CleanTitle(string title)
        {
            if (string.IsNullOrEmpty(title)) return "";
            string t = Regex.Replace(title, "[\\u2122\\u00AE\\u00A9\\u0000-\\u001F]", " ");
            t = Regex.Replace(t, @"\s+", " ").Trim();
            return t.Trim('"').Trim();
        }

        private static bool IsPlausibleGameTitle(string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return false;
            string n = (" " + title.ToLowerInvariant()).Replace("  ", " ");
            foreach (string key in NonGameKeywords)
            {
                if (n.IndexOf(key, StringComparison.Ordinal) >= 0) return false;
            }
            return true;
        }

        private static bool ContainsText(string text, string value)
        {
            return !string.IsNullOrEmpty(text) && text.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string CleanDisplayIcon(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw.Trim();
            if (s.StartsWith("\""))
            {
                int end = s.IndexOf('"', 1);
                if (end > 1) s = s.Substring(1, end - 1);
            }
            else
            {
                int comma = s.LastIndexOf(',');
                if (comma > 0 && Regex.IsMatch(s.Substring(comma + 1).Trim(), @"^-?\d+$")) s = s.Substring(0, comma);
            }
            s = Environment.ExpandEnvironmentVariables(s.Trim());
            return File.Exists(s) ? s : "";
        }

        private static string ReadVdfValue(string text, string key)
        {
            Match m = Regex.Match(text, @"""" + Regex.Escape(key) + @"""\s+""([^""]*)""");
            return m.Success ? m.Groups[1].Value : "";
        }

        private static string JsonField(string text, string name)
        {
            Match m = Regex.Match(text, @"""" + Regex.Escape(name) + @"""\s*:\s*""((?:\\.|[^""\\])*)""");
            if (!m.Success) return "";
            string raw = m.Groups[1].Value;
            try { return Regex.Unescape(raw); } catch { return raw; }
        }

        private static string FindRegistryIcon(List<UninstallEntry> uninstall, string title, string dir)
        {
            string titleKey = Classifier.NormalizeTitle(title);
            string dirKey = NormalizeDir(dir);
            foreach (UninstallEntry entry in uninstall)
            {
                bool titleMatch = titleKey.Length > 0 && Classifier.NormalizeTitle(entry.DisplayName) == titleKey;
                bool dirMatch = dirKey.Length > 0 && string.Equals(NormalizeDir(entry.InstallLocation), dirKey, StringComparison.OrdinalIgnoreCase);
                if (!titleMatch && !dirMatch) continue;
                string icon = CleanDisplayIcon(entry.DisplayIcon);
                if (icon.Length > 0) return icon;
            }
            return "";
        }

        private static bool IsJunkExeName(string name)
        {
            string n = name.ToLowerInvariant();
            string[] junk = new string[]
            {
                "unins", "uninstall", "setup", "install", "crash", "report", "redist", "vcredist", "dxsetup",
                "dxwebsetup", "dotnet", "oalinst", "prereq", "easyanticheat", "easyanticheat_eos", "battleye",
                "beservice", "touchup", "activate", "cleanup", "repair", "update", "updater", "helper", "service",
                "telemetry", "createprocess", "watchdog", "eac_", "_eac", "_be", "be_", "error", "dump",
                "capture", "overlay", "benchmark", "server", "dedicated", "editor", "sdk", "tool", "config"
            };
            foreach (string j in junk)
            {
                if (n.IndexOf(j, StringComparison.Ordinal) >= 0) return true;
            }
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
                    if (isRoot) score += 120; else if (lower.IndexOf("launcher") >= 0) score -= 15;
                    if (lower.IndexOf("launcher") >= 0) score -= 120;
                    if (lower.IndexOf("game") >= 0) score += 15;
                    try { long length = new FileInfo(file).Length; score += Math.Min(200.0, Math.Log10(length + 10.0) * 22.0); } catch { }
                    if (score > bestScore) { bestScore = score; best = file; }
                }
            }
            return best;
        }

        // ---- Steam ----

        private static List<Game> ScanSteam(List<UninstallEntry> uninstall)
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

            List<string> baseRoots = roots.Where(r => r.Length > 0).ToList();
            foreach (string root in baseRoots)
            {
                string vdf = Path.Combine(root, @"steamapps\libraryfolders.vdf");
                if (!File.Exists(vdf)) continue;
                try
                {
                    string text = File.ReadAllText(vdf);
                    MatchCollection matches = Regex.Matches(text, @"^[ \t]*""path""\s+""([^""]+)""", RegexOptions.Multiline);
                    foreach (Match m in matches)
                    {
                        string p = NormalizeDir(m.Groups[1].Value.Replace("\\\\", "\\"));
                        if (p.Length > 0) roots.Add(p);
                    }
                    MatchCollection oldMatches = Regex.Matches(text, @"^[ \t]*""\d+""\s+""([^""]+)""", RegexOptions.Multiline);
                    foreach (Match m in oldMatches)
                    {
                        string p = NormalizeDir(m.Groups[1].Value.Replace("\\\\", "\\"));
                        if (p.Length > 0) roots.Add(p);
                    }
                }
                catch (Exception ex) { AppLog.Error("steam library folders", ex); }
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
                        Match idMatch = Regex.Match(Path.GetFileName(manifest), @"appmanifest_(\d+)\.acf$");
                        if (!idMatch.Success) continue;
                        string appId = idMatch.Groups[1].Value;
                        if (SkipSteamAppIds.Contains(appId)) continue;
                        string text = File.ReadAllText(manifest);
                        string title = CleanTitle(ReadVdfValue(text, "name"));
                        if (!IsPlausibleGameTitle(title)) continue;
                        string installDirName = ReadVdfValue(text, "installdir");
                        if (string.IsNullOrEmpty(installDirName)) continue;
                        string dir = NormalizeDir(Path.Combine(apps, "common", installDirName));
                        if (!seenDirs.Add(dir) || !Directory.Exists(dir)) continue;
                        long size = 0;
                        long.TryParse(ReadVdfValue(text, "SizeOnDisk"), out size);
                        string exe = FindGameExe(dir, title);
                        string icon = FindRegistryIcon(uninstall, title, dir);
                        if (icon.Length == 0) icon = exe;
                        games.Add(new Game
                        {
                            Id = "steam:" + appId,
                            Title = title,
                            Platform = "Steam",
                            Category = Classifier.Classify(title),
                            InstallDir = dir,
                            LaunchTarget = "steam://rungameid/" + appId,
                            LaunchArgs = "",
                            IsUri = true,
                            Source = "Steam",
                            IconPath = icon,
                            SizeBytes = size
                        });
                    }
                    catch (Exception ex) { AppLog.Error("steam manifest", ex); }
                }
            }
            return games;
        }

        // ---- shared game builder ----

        private static Game BuildExeGame(string id, string platform, string source, string title, string dir, long sizeBytes, string preferredIcon, List<UninstallEntry> uninstall)
        {
            string exe = FindGameExe(dir, title);
            string icon = CleanDisplayIcon(preferredIcon ?? "");
            if (icon.Length == 0) icon = FindRegistryIcon(uninstall, title, dir);
            if (string.IsNullOrEmpty(exe) && icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                && !IsJunkExeName(Path.GetFileNameWithoutExtension(icon))) exe = icon;
            if (string.IsNullOrEmpty(exe)) return null;
            if (icon.Length == 0) icon = exe;
            return new Game
            {
                Id = id, Title = title, Platform = platform, Category = Classifier.Classify(title),
                InstallDir = dir, LaunchTarget = exe, LaunchArgs = "", IsUri = false, Source = source,
                IconPath = icon, SizeBytes = sizeBytes
            };
        }

        // ---- Epic ----

        private static List<Game> ScanEpic(List<UninstallEntry> uninstall)
        {
            List<Game> games = new List<Game>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Regex uriRegex = new Regex("com\\.epicgames\\.launcher://apps/([^?\"\\s]+)", RegexOptions.IgnoreCase);
            foreach (UninstallEntry entry in uninstall)
            {
                if (!ContainsText(entry.UninstallString, "com.epicgames.launcher://apps/")) continue;
                Match m = uriRegex.Match(entry.UninstallString ?? "");
                if (!m.Success) continue;
                string title = CleanTitle(entry.DisplayName);
                if (!IsPlausibleGameTitle(title)) continue;
                string appPath = m.Groups[1].Value.TrimEnd('/');
                string dir = NormalizeDir(entry.InstallLocation);
                string icon = CleanDisplayIcon(entry.DisplayIcon);
                if ((dir.Length == 0 || !Directory.Exists(dir)) && icon.Length > 0) dir = NormalizeDir(Path.GetDirectoryName(icon));
                if (dir.Length == 0 || !Directory.Exists(dir)) continue;
                if (!seen.Add(dir)) continue;
                string exe = FindGameExe(dir, title);
                games.Add(new Game
                {
                    Id = "epic:" + appPath, Title = title, Platform = "Epic", Category = Classifier.Classify(title),
                    InstallDir = dir,
                    LaunchTarget = "com.epicgames.launcher://apps/" + appPath + "?action=launch&silent=true",
                    LaunchArgs = "", IsUri = true, Source = "Epic",
                    IconPath = icon.Length > 0 ? icon : exe
                });
            }
            // Fallback for Epic installs that keep a plain manifest.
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
                        if (!IsPlausibleGameTitle(title) || dir.Length == 0 || !Directory.Exists(dir)) continue;
                        if (!seen.Add(dir)) continue;
                        string relExe = JsonField(text, "LaunchExecutable").Replace('/', '\\').TrimStart('\\');
                        string fullExe = relExe.Length > 0 ? Path.Combine(dir, relExe) : "";
                        string exe = File.Exists(fullExe) ? fullExe : FindGameExe(dir, title);
                        if (string.IsNullOrEmpty(exe)) continue;
                        string appName = JsonField(text, "AppName");
                        bool useUri = !string.IsNullOrEmpty(appName);
                        games.Add(new Game
                        {
                            Id = "epic:" + (useUri ? appName : exe), Title = title, Platform = "Epic",
                            Category = Classifier.Classify(title), InstallDir = dir,
                            LaunchTarget = useUri ? "com.epicgames.launcher://apps/" + appName + "?action=launch&silent=true" : exe,
                            LaunchArgs = "", IsUri = useUri, Source = "Epic", IconPath = exe
                        });
                    }
                    catch (Exception ex) { AppLog.Error("epic manifest", ex); }
                }
            }
            return games;
        }

        // ---- GOG ----

        private static List<Game> ScanGog(List<UninstallEntry> uninstall)
        {
            List<Game> games = new List<Game>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            RegistryView[] views = new RegistryView[] { RegistryView.Registry64, RegistryView.Registry32 };
            foreach (RegistryView view in views)
            {
                try
                {
                    using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (RegistryKey root = baseKey.OpenSubKey(@"SOFTWARE\GOG.com\Games"))
                    {
                        if (root == null) continue;
                        foreach (string sub in root.GetSubKeyNames())
                        {
                            try
                            {
                                using (RegistryKey key = root.OpenSubKey(sub))
                                {
                                    if (key == null) continue;
                                    string title = CleanTitle(RegistryScanner.ReadValueString(key, "gameName"));
                                    string dir = NormalizeDir(RegistryScanner.ReadValueString(key, "path"));
                                    if (!IsPlausibleGameTitle(title) || dir.Length == 0 || !Directory.Exists(dir)) continue;
                                    if (!seen.Add(dir)) continue;
                                    string launchCommand = RegistryScanner.ReadValueString(key, "launchCommand");
                                    string launchParam = RegistryScanner.ReadValueString(key, "launchParam");
                                    string exe = FindGameExe(dir, title);
                                    string target = File.Exists(launchCommand) ? launchCommand : exe;
                                    if (string.IsNullOrEmpty(target)) continue;
                                    games.Add(new Game
                                    {
                                        Id = "gog:" + sub, Title = title, Platform = "GOG", Category = Classifier.Classify(title),
                                        InstallDir = dir, LaunchTarget = target, LaunchArgs = launchParam, IsUri = false,
                                        Source = "GOG", IconPath = exe.Length > 0 ? exe : target
                                    });
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch (Exception ex) { AppLog.Error("gog registry", ex); }
            }
            return games;
        }

        // ---- EA ----

        private static List<Game> ScanEa(List<UninstallEntry> uninstall)
        {
            List<Game> games = new List<Game>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (UninstallEntry entry in uninstall)
            {
                string dir = NormalizeDir(entry.InstallLocation);
                string pub = entry.Publisher ?? "";
                bool looksEa = ContainsText(pub, "Electronic Arts")
                    || dir.IndexOf("\\EA Games\\", StringComparison.OrdinalIgnoreCase) >= 0
                    || dir.IndexOf("\\Origin Games\\", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!looksEa) continue;
                string title = CleanTitle(entry.DisplayName);
                if (!IsPlausibleGameTitle(title) || dir.Length == 0 || !Directory.Exists(dir)) continue;
                if (!seen.Add(dir)) continue;
                long size = entry.EstimatedSizeKb > 0 ? entry.EstimatedSizeKb * 1024L : 0;
                Game g = BuildExeGame("ea:" + entry.KeyName, "EA", "Registry", title, dir, size, entry.DisplayIcon, uninstall);
                if (g != null) games.Add(g);
            }
            RegistryView[] views = new RegistryView[] { RegistryView.Registry64, RegistryView.Registry32 };
            foreach (RegistryView view in views)
            {
                try
                {
                    using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (RegistryKey root = baseKey.OpenSubKey(@"SOFTWARE\EA Games"))
                    {
                        if (root == null) continue;
                        foreach (string sub in root.GetSubKeyNames())
                        {
                            try
                            {
                                using (RegistryKey key = root.OpenSubKey(sub))
                                {
                                    if (key == null) continue;
                                    string title = CleanTitle(sub);
                                    string dir = NormalizeDir(RegistryScanner.ReadValueString(key, "Install Dir"));
                                    if (dir.Length == 0) dir = NormalizeDir(RegistryScanner.ReadValueString(key, "InstallDir"));
                                    if (!IsPlausibleGameTitle(title) || dir.Length == 0 || !Directory.Exists(dir)) continue;
                                    if (!seen.Add(dir)) continue;
                                    Game g = BuildExeGame("ea:" + title, "EA", "Registry", title, dir, 0, null, uninstall);
                                    if (g != null) games.Add(g);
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

        // ---- Ubisoft ----

        private static List<Game> ScanUbisoft(List<UninstallEntry> uninstall)
        {
            List<Game> games = new List<Game>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (UninstallEntry entry in uninstall)
            {
                if (!ContainsText(entry.Publisher, "Ubisoft")) continue;
                string title = CleanTitle(entry.DisplayName);
                string dir = NormalizeDir(entry.InstallLocation);
                if (!IsPlausibleGameTitle(title) || dir.Length == 0 || !Directory.Exists(dir)) continue;
                if (!seen.Add(dir)) continue;
                long size = entry.EstimatedSizeKb > 0 ? entry.EstimatedSizeKb * 1024L : 0;
                Game g = BuildExeGame("ubisoft:" + entry.KeyName, "Ubisoft", "Registry", title, dir, size, entry.DisplayIcon, uninstall);
                if (g != null) games.Add(g);
            }
            return games;
        }

        // ---- Battle.net ----

        private static List<Game> ScanBattleNet(List<UninstallEntry> uninstall)
        {
            List<Game> games = new List<Game>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (UninstallEntry entry in uninstall)
            {
                string pub = entry.Publisher ?? "";
                if (!ContainsText(pub, "Blizzard") && !ContainsText(pub, "Activision Blizzard")) continue;
                string title = CleanTitle(entry.DisplayName);
                string dir = NormalizeDir(entry.InstallLocation);
                if (!IsPlausibleGameTitle(title) || dir.Length == 0 || !Directory.Exists(dir)) continue;
                if (!seen.Add(dir)) continue;
                long size = entry.EstimatedSizeKb > 0 ? entry.EstimatedSizeKb * 1024L : 0;
                Game g = BuildExeGame("battlenet:" + entry.KeyName, "Battle.net", "Registry", title, dir, size, entry.DisplayIcon, uninstall);
                if (g != null) games.Add(g);
            }
            return games;
        }

        // ---- Roblox ----

        private static List<Game> ScanRoblox(List<UninstallEntry> uninstall)
        {
            List<Game> games = new List<Game>();
            string versions = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Roblox\Versions");
            if (!Directory.Exists(versions)) return games;
            string bestExe = "";
            DateTime bestTime = DateTime.MinValue;
            string[] folders;
            try { folders = Directory.GetDirectories(versions, "version-*"); } catch { return games; }
            foreach (string folder in folders)
            {
                try
                {
                    string exe = Path.Combine(folder, "RobloxPlayerBeta.exe");
                    if (!File.Exists(exe)) continue;
                    DateTime stamp = File.GetLastWriteTimeUtc(exe);
                    if (stamp > bestTime) { bestTime = stamp; bestExe = exe; }
                }
                catch { }
            }
            if (bestExe.Length > 0)
            {
                games.Add(new Game
                {
                    Id = "roblox:player", Title = "Roblox", Platform = "Roblox", Category = "Casual",
                    InstallDir = Path.GetDirectoryName(bestExe), LaunchTarget = bestExe, LaunchArgs = "",
                    IsUri = false, Source = "Roblox", IconPath = bestExe, SizeBytes = 0
                });
            }
            return games;
        }

        // ---- Xbox ----

        private static List<Game> ScanXbox(List<UninstallEntry> uninstall)
        {
            List<Game> games = new List<Game>();
            string root = Path.Combine(Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? "C:\\", "XboxGames");
            if (!Directory.Exists(root)) return games;
            string[] folders;
            try { folders = Directory.GetDirectories(root); } catch { return games; }
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string folder in folders)
            {
                try
                {
                    string title = CleanTitle(Path.GetFileName(folder));
                    if (!IsPlausibleGameTitle(title)) continue;
                    string content = Path.Combine(folder, "Content");
                    string dir = Directory.Exists(content) ? content : folder;
                    if (!seen.Add(NormalizeDir(dir))) continue;
                    Game g = BuildExeGame("xbox:" + title, "Xbox", "Xbox", title, dir, 0, null, uninstall);
                    if (g != null) games.Add(g);
                }
                catch { }
            }
            return games;
        }

        // ---- Riot ----

        private static List<Game> ScanRiot(List<UninstallEntry> uninstall)
        {
            List<Game> games = new List<Game>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (UninstallEntry entry in uninstall)
            {
                if (!ContainsText(entry.Publisher, "Riot Games")) continue;
                string title = CleanTitle(entry.DisplayName);
                string dir = NormalizeDir(entry.InstallLocation);
                if (!IsPlausibleGameTitle(title) || dir.Length == 0 || !Directory.Exists(dir)) continue;
                if (!seen.Add(dir)) continue;
                Game g = BuildExeGame("riot:" + entry.KeyName, "Riot", "Registry", title, dir, 0, entry.DisplayIcon, uninstall);
                if (g != null) games.Add(g);
            }
            string root = Path.Combine(Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? "C:\\", "Riot Games");
            if (Directory.Exists(root))
            {
                string[] folders;
                try { folders = Directory.GetDirectories(root); } catch { folders = new string[0]; }
                foreach (string folder in folders)
                {
                    try
                    {
                        string title = CleanTitle(Path.GetFileName(folder));
                        string dir = NormalizeDir(folder);
                        if (!IsPlausibleGameTitle(title) || seen.Contains(dir)) continue;
                        seen.Add(dir);
                        Game g = BuildExeGame("riot:" + title, "Riot", "Folder", title, dir, 0, null, uninstall);
                        if (g != null) games.Add(g);
                    }
                    catch { }
                }
            }
            return games;
        }

        // ---- Standalone games from the Windows uninstall list ----

        private static bool IsIgnoredStandalonePublisher(string publisher)
        {
            string[] ignored = new string[]
            {
                "Valve", "Epic Games", "Electronic Arts", "Ubisoft", "Blizzard", "Activision", "Roblox", "Riot Games",
                "Microsoft", "Windows", "GOG", "Xbox", "NVIDIA", "AMD", "Intel", "Realtek", "Logitech", "Razer",
                "Corsair", "SteelSeries", "Apple", "Google", "Mozilla", "Adobe", "JetBrains", "Python", "Git",
                "Docker", "Oracle", "Java", "BlueStack", "LDPlayer", "Nox", "MSI", "Micro-Star", "ASUS", "AOMEI",
                "Piriform", "CCleaner", "Malwarebytes", "Avast", "AVG", "Norton", "McAfee", "Kaspersky", "Bitdefender", "ESET"
            };
            foreach (string name in ignored)
            {
                if (ContainsText(publisher, name)) return true;
            }
            return false;
        }

        private static List<Game> ScanStandalone(List<UninstallEntry> uninstall)
        {
            List<Game> games = new List<Game>();
            string localApp = NormalizeDir(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            string roamingApp = NormalizeDir(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
            foreach (UninstallEntry entry in uninstall)
            {
                try
                {
                    if (entry.SystemComponent == 1) continue;
                    if (!string.IsNullOrEmpty(entry.ParentKeyName)) continue;
                    if (ContainsText(entry.ReleaseType, "Update") || ContainsText(entry.ReleaseType, "Hotfix")
                        || ContainsText(entry.ReleaseType, "Security")) continue;
                    string title = CleanTitle(entry.DisplayName);
                    if (!IsPlausibleGameTitle(title)) continue;
                    string pub = entry.Publisher ?? "";
                    if (string.IsNullOrWhiteSpace(pub)) continue;
                    if (IsIgnoredStandalonePublisher(pub)) continue;
                    string dir = NormalizeDir(entry.InstallLocation);
                    if (dir.Length == 0 || !Directory.Exists(dir)) continue;
                    if ((localApp.Length > 0 && dir.StartsWith(localApp + "\\", StringComparison.OrdinalIgnoreCase))
                        || (roamingApp.Length > 0 && dir.StartsWith(roamingApp + "\\", StringComparison.OrdinalIgnoreCase))) continue;
                    bool gameSignal = Classifier.Classify(title) != "Other"
                        || ContainsText(pub, "Games") || ContainsText(pub, "Entertainment") || ContainsText(pub, "Interactive")
                        || Regex.IsMatch(dir, @"(^|\\)Games?($|\\)", RegexOptions.IgnoreCase);
                    if (!gameSignal) continue;
                    long size = entry.EstimatedSizeKb > 0 ? entry.EstimatedSizeKb * 1024L : 0;
                    Game g = BuildExeGame("registry:" + entry.KeyName, "Standalone", "Registry", title, dir, size, entry.DisplayIcon, uninstall);
                    if (g != null) games.Add(g);
                }
                catch { }
            }
            return games;
        }
    }

    public static class AppState
    {
        public static bool SettingsOpen;
        public static bool DetailOpen;
    }

    public static class AppText
    {
        public static string ModeLabel(string mode)
        {
            switch (mode ?? "")
            {
                case "windowed": return "Windowed";
                case "borderless": return "Borderless";
                case "fullscreen": return "Fullscreen";
                default: return "Default";
            }
        }

        public static bool IsMode(string mode)
        {
            return mode == "windowed" || mode == "borderless" || mode == "fullscreen";
        }
    }

    // Short line shown on the cover in the details panel. Games without an entry get a generic line.
    public static class Descriptions
    {
        private static readonly Dictionary<string, string> Known = Create();

        private static void Add(Dictionary<string, string> d, string key, string text) { d[key] = text; }

        private static Dictionary<string, string> Create()
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Add(d, "steam-730", "Five-versus-five tactical FPS. Round-based matches with buys, economy, and ranked play.");
            Add(d, "steam-1238840", "World War I shooter with tanks, planes, and huge battles.");
            Add(d, "steam-236390", "Free-to-play war game with tanks, planes, and ships in one hangar.");
            Add(d, "steam-552990", "Free-to-play naval battles. Command warships from the First World War to modern fleets.");
            Add(d, "steam-686810", "50-versus-50 World War II shooter. Squad play on large maps.");
            Add(d, "roblox", "Millions of free games and worlds made by players. Play solo or with friends.");
            Add(d, "steam-570", "Free-to-play MOBA. Two teams of five fight to destroy the enemy base.");
            Add(d, "steam-1172470", "Free-to-play hero shooter. Pick a legend and fight in three-player squads.");
            Add(d, "steam-271590", "Crime open-world action. Build a crew and plan heists in Los Santos.");
            Add(d, "steam-1245620", "Action RPG in a dark fantasy world. Explore the Lands Between and become Elden Lord.");
            Add(d, "steam-1091500", "Open-world RPG. Create your character and build a name in Night City.");
            Add(d, "steam-292030", "Action RPG. Hunt monsters as Geralt in a huge open world.");
            Add(d, "steam-578080", "Free-to-play battle royale. 100 players drop, loot, and fight for the last win.");
            Add(d, "steam-359550", "Tactical shooter. Breach walls and fight indoors, round after round.");
            Add(d, "steam-1085660", "Free-to-play loot shooter. Play story missions and raids with friends.");
            Add(d, "steam-413150", "Relaxing farm life sim. Grow crops, raise animals, and make friends.");
            Add(d, "steam-105600", "2D sandbox adventure. Build, explore, and fight in a world you shape.");
            Add(d, "steam-1145360", "Action roguelike. Fight from the Underworld to Mount Olympus.");
            Add(d, "steam-1203220", "Free-to-play battle royale. 100 players fight in a shrinking zone.");
            Add(d, "steam-378648", "Free-to-play anime action RPG. Explore a fantasy world with four-person co-op.");
            Add(d, "steam-1808500", "Free-to-play hero battle royale. Pick a legend and fight in squads.");
            Add(d, "steam-252490", "Survival game. Gather, build, and fight for resources. Other players are a real threat.");
            Add(d, "steam-1966720", "Co-op zombie survival. Bring friends and stay alive.");
            Add(d, "steam-739630", "Free-to-play class shooter. Team-based objective play.");
            Add(d, "steam-232090", "Co-op zombie shooter. Kill the zeds and stay alive with friends.");
            Add(d, "steam-4000", "Free-to-play physics sandbox. Build machines and share them online.");
            Add(d, "steam-242760", "Survival adventure on a forested island. Fight, build, and find your son.");
            Add(d, "steam-489830", "Open-world fantasy RPG. Dragon attacks return to Skyrim.");
            Add(d, "steam-377160", "Open-world RPG in a wasteland. Fight for survival in post-nuclear America.");
            Add(d, "steam-892970", "Viking survival and exploration. Fight, build, and sail with friends.");
            Add(d, "steam-227300", "Truck driving sim. Haul cargo across Europe and build your own company.");
            return d;
        }

        public static string For(Game game)
        {
            if (game == null) return "";
            string key = ArtLoader.KeyForGame(game);
            string text;
            if (key != null && !game.IsCustom && Known.TryGetValue(key, out text)) return text;
            return string.Format(CultureInfo.InvariantCulture, "A {0} game on {1}.", (game.Category ?? "Other").ToLowerInvariant(), game.Platform ?? "this PC");
        }
    }
    public class MainWindow
    {
        private readonly Window _window;
        private readonly Border WindowFrame;
        private readonly Button BtnMin;
        private readonly Button BtnMax;
        private readonly Button BtnClose;
        private readonly TextBlock MaxGlyph;
        private readonly StackPanel NavPanel;
        private readonly TextBlock PageTitle;
        private readonly TextBlock PageSubtitle;
        private readonly Border SearchBorder;
        private readonly TextBox SearchBox;
        private readonly TextBlock SearchHint;
        private readonly Button BtnAdd;
        private readonly Button BtnRescan;
        private readonly TextBlock RescanLabel;
        private readonly ScrollViewer LibraryScroll;
        private readonly StackPanel GroupsPanel;
        private readonly StackPanel EmptyPanel;
        private readonly TextBlock EmptyGlyph;
        private readonly TextBlock EmptyTitle;
        private readonly TextBlock EmptyText;
        private readonly Border Toast;
        private readonly TextBlock ToastGlyph;
        private readonly TextBlock ToastText;
        private readonly Grid AddOverlay;
        private readonly TextBox CustomNameBox;
        private readonly TextBox CustomPathBox;
        private readonly Button BtnBrowse;
        private readonly Button BtnCycleCategory;
        private readonly Button BtnCancelCustom;
        private readonly Button BtnSaveCustom;
        private readonly TextBlock CategoryLabel;
        private readonly DispatcherTimer _toastTimer;

        // Settings menu, details panel, tray and layout
        private readonly Button BtnSettings;
        private readonly Grid SettingsOverlay;
        private readonly Border SettingsCard;
        private readonly Button BtnSettingsClose;
        private readonly Button BtnClearProvider;
        private readonly WrapPanel ProviderPanel;
        private readonly Button ThemeDark;
        private readonly Button ThemeLight;
        private readonly WrapPanel SortPanel;
        private readonly WrapPanel LayoutPanel;
        private readonly WrapPanel DefaultModePanel;
        private readonly TextBox GlobalArgsBox;
        private readonly CheckBox ChkMinimize;
        private readonly CheckBox ChkBorderlessMax;
        private readonly TextBlock SettingsNote;
        private readonly Button BtnSettingsDone;
        private readonly Grid DetailOverlay;
        private readonly Border DetailCard;
        private readonly Grid DetailCoverHost;
        private readonly Border DetailPill;
        private readonly System.Windows.Shapes.Ellipse DetailPillDot;
        private readonly TextBlock DetailPillText;
        private readonly TextBlock DetailCategory;
        private readonly TextBlock DetailTagline;
        private readonly TextBlock DetailSize;
        private readonly TextBlock DetailTitle;
        private readonly Button BtnDetailClose;
        private readonly TextBlock DetailDescription;
        private readonly Button ModeDefault;
        private readonly Button ModeWindowed;
        private readonly Button ModeBorderless;
        private readonly Button ModeFullscreen;
        private readonly TextBlock DetailModeNote;
        private readonly TextBox DetailArgsBox;
        private readonly TextBlock DetailArgsNote;
        private AppSettings _settings = AppSettings.Load(AppLog.SettingsPath);
        private Game _detailGame;
        private bool _loadingSettings;
        private bool _trayShown;
        private bool _closeToExit;
        private readonly List<List<Game>> _shownRows = new List<List<Game>>();
        private WrapPanel[] _gridWraps;
        private bool _planList;
        private double _lastLayoutWidth = -1;

        private List<Game> _autoGames = new List<Game>();
        private List<Game> _customGames = new List<Game>();
        private List<Game> _games = new List<Game>();
        private string _filterKey = "all";
        private bool _suppressNav;
        private bool _scanning;
        private int _categoryIndex;
        private string _lastLaunchId = "";
        private int _lastLaunchTick;

        public Window Window { get { return _window; } }

        public MainWindow()
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream stream = asm.GetManifestResourceStream("GameDeck.xaml"))
            {
                if (stream == null) throw new InvalidOperationException("The GameDeck.xaml resource is missing.");
                _window = (Window)XamlReader.Load(stream);
            }
            WindowFrame = Find<Border>("WindowFrame");
            BtnMin = Find<Button>("BtnMin");
            BtnMax = Find<Button>("BtnMax");
            BtnClose = Find<Button>("BtnClose");
            MaxGlyph = Find<TextBlock>("MaxGlyph");
            NavPanel = Find<StackPanel>("NavPanel");
            PageTitle = Find<TextBlock>("PageTitle");
            PageSubtitle = Find<TextBlock>("PageSubtitle");
            SearchBorder = Find<Border>("SearchBorder");
            SearchBox = Find<TextBox>("SearchBox");
            SearchHint = Find<TextBlock>("SearchHint");
            BtnAdd = Find<Button>("BtnAdd");
            BtnRescan = Find<Button>("BtnRescan");
            RescanLabel = Find<TextBlock>("RescanLabel");
            LibraryScroll = Find<ScrollViewer>("LibraryScroll");
            GroupsPanel = Find<StackPanel>("GroupsPanel");
            EmptyPanel = Find<StackPanel>("EmptyPanel");
            EmptyGlyph = Find<TextBlock>("EmptyGlyph");
            EmptyTitle = Find<TextBlock>("EmptyTitle");
            EmptyText = Find<TextBlock>("EmptyText");
            Toast = Find<Border>("Toast");
            ToastGlyph = Find<TextBlock>("ToastGlyph");
            ToastText = Find<TextBlock>("ToastText");
            AddOverlay = Find<Grid>("AddOverlay");
            CustomNameBox = Find<TextBox>("CustomNameBox");
            CustomPathBox = Find<TextBox>("CustomPathBox");
            BtnBrowse = Find<Button>("BtnBrowse");
            BtnCycleCategory = Find<Button>("BtnCycleCategory");
            BtnCancelCustom = Find<Button>("BtnCancelCustom");
            BtnSaveCustom = Find<Button>("BtnSaveCustom");
            CategoryLabel = Find<TextBlock>("CategoryLabel");
            BtnSettings = Find<Button>("BtnSettings");
            SettingsOverlay = Find<Grid>("SettingsOverlay");
            SettingsCard = Find<Border>("SettingsCard");
            BtnSettingsClose = Find<Button>("BtnSettingsClose");
            BtnClearProvider = Find<Button>("BtnClearProvider");
            ProviderPanel = Find<WrapPanel>("ProviderPanel");
            ThemeDark = Find<Button>("ThemeDark");
            ThemeLight = Find<Button>("ThemeLight");
            SortPanel = Find<WrapPanel>("SortPanel");
            LayoutPanel = Find<WrapPanel>("LayoutPanel");
            DefaultModePanel = Find<WrapPanel>("DefaultModePanel");
            GlobalArgsBox = Find<TextBox>("GlobalArgsBox");
            ChkMinimize = Find<CheckBox>("ChkMinimize");
            ChkBorderlessMax = Find<CheckBox>("ChkBorderlessMax");
            SettingsNote = Find<TextBlock>("SettingsNote");
            BtnSettingsDone = Find<Button>("BtnSettingsDone");
            DetailOverlay = Find<Grid>("DetailOverlay");
            DetailCard = Find<Border>("DetailCard");
            DetailCoverHost = Find<Grid>("DetailCoverHost");
            DetailPill = Find<Border>("DetailPill");
            DetailPillDot = Find<System.Windows.Shapes.Ellipse>("DetailPillDot");
            DetailPillText = Find<TextBlock>("DetailPillText");
            DetailCategory = Find<TextBlock>("DetailCategory");
            DetailTagline = Find<TextBlock>("DetailTagline");
            DetailSize = Find<TextBlock>("DetailSize");
            DetailTitle = Find<TextBlock>("DetailTitle");
            BtnDetailClose = Find<Button>("BtnDetailClose");
            DetailDescription = Find<TextBlock>("DetailDescription");
            ModeDefault = Find<Button>("ModeDefault");
            ModeWindowed = Find<Button>("ModeWindowed");
            ModeBorderless = Find<Button>("ModeBorderless");
            ModeFullscreen = Find<Button>("ModeFullscreen");
            DetailModeNote = Find<TextBlock>("DetailModeNote");
            DetailArgsBox = Find<TextBox>("DetailArgsBox");
            DetailArgsNote = Find<TextBlock>("DetailArgsNote");

            _toastTimer = new DispatcherTimer();
            _toastTimer.Interval = TimeSpan.FromSeconds(4.5);
            _toastTimer.Tick += delegate { _toastTimer.Stop(); Toast.Visibility = Visibility.Collapsed; };

            BtnMin.Click += delegate { _window.WindowState = WindowState.Minimized; };
            BtnMax.Click += delegate
            {
                _window.WindowState = _window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            };
            BtnClose.Click += delegate { _window.Close(); };
            BtnAdd.Click += BtnAdd_Click;
            BtnRescan.Click += BtnRescan_Click;
            BtnBrowse.Click += BtnBrowse_Click;
            BtnCycleCategory.Click += BtnCycleCategory_Click;
            BtnCancelCustom.Click += delegate { HideAddOverlay(); };
            BtnSaveCustom.Click += BtnSaveCustom_Click;
            SearchBox.TextChanged += SearchBox_TextChanged;
            SearchBox.GotKeyboardFocus += delegate { SearchBorder.BorderBrush = (Brush)_window.FindResource("LineFocus"); };
            SearchBox.LostKeyboardFocus += delegate { SearchBorder.BorderBrush = (Brush)_window.FindResource("LineControl"); };
            _window.StateChanged += Window_StateChanged;
            _window.Loaded += Window_Loaded;
            _window.KeyDown += Window_KeyDown;
            _window.Closing += Window_Closing;

            BtnSettings.Click += delegate { ShowSettingsOverlay(); };
            BtnSettingsClose.Click += delegate { HideSettingsOverlay(); };
            BtnSettingsDone.Click += delegate { HideSettingsOverlay(); };
            BtnClearProvider.Click += delegate { ClearProvider(); };
            ThemeDark.Click += delegate { SetTheme("dark"); };
            ThemeLight.Click += delegate { SetTheme("light"); };
            ChkMinimize.Click += delegate { if (!_loadingSettings) { _settings.MinimizeToTray = ChkMinimize.IsChecked == true; SaveSettings(); } };
            ChkBorderlessMax.Click += delegate { if (!_loadingSettings) { _settings.BorderlessStretch = ChkBorderlessMax.IsChecked == true; SaveSettings(); SettingsNote.Text = "Saved."; } };
            ThemeDark.Tag = "dark";
            ThemeLight.Tag = "light";
            GlobalArgsBox.LostKeyboardFocus += delegate { CommitGlobalArgs(); };
            GlobalArgsBox.KeyDown += delegate(object s, KeyEventArgs k)
            {
                if (k.Key == Key.Enter) { CommitGlobalArgs(); k.Handled = true; }
            };
            BtnDetailClose.Click += delegate { HideDetail(); };
            ModeDefault.Click += delegate { SetGameMode("default"); };
            ModeWindowed.Click += delegate { SetGameMode("windowed"); };
            ModeBorderless.Click += delegate { SetGameMode("borderless"); };
            ModeFullscreen.Click += delegate { SetGameMode("fullscreen"); };
            DetailArgsBox.TextChanged += delegate { if (!_loadingSettings) { DetailArgsNote.Text = "Press Enter to apply."; } };
            DetailArgsBox.KeyDown += delegate(object s, KeyEventArgs k)
            {
                if (k.Key == Key.Enter) { CommitDetailArgs(); k.Handled = true; }
            };
            DetailArgsBox.LostKeyboardFocus += delegate { CommitDetailArgs(); };
            // The XAML root is loaded before these handlers exist, so wire the dialog backdrops here.
            AddOverlay.MouseLeftButtonDown += Overlay_BackgroundDown;
            DetailOverlay.MouseLeftButtonDown += Overlay_BackgroundDown;
            SettingsOverlay.MouseLeftButtonDown += Overlay_BackgroundDown;
            DetailArgsBox.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs k) { InnerScroll_PreviewMouseWheel(s, k); };
            DetailDescription.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs k) { InnerScroll_PreviewMouseWheel(s, k); };
            DetailModeNote.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs k) { InnerScroll_PreviewMouseWheel(s, k); };
            _window.SizeChanged += Window_SizeChanged;

            LoadLibrary();
            _settings = AppSettings.Load(AppLog.SettingsPath);
            ApplySettingsToGames();
            ThemeManager.Apply(_window, _settings.Theme);
            UpdateThemeControls();
            RebuildNav();
            ApplyFilter();
        }

        private T Find<T>(string name) where T : class
        {
            T value = _window.FindName(name) as T;
            if (value == null) throw new InvalidOperationException("UI element not found: " + name);
            return value;
        }

        // ---- data and persistence ----

        private void LoadLibrary()
        {
            List<Game> cached = ReadJson<List<Game>>(AppLog.CatalogPath);
            List<Game> custom = ReadJson<List<Game>>(AppLog.CustomPath);
            _autoGames = cached == null ? new List<Game>() : cached.Where(g => g != null).ToList();
            _customGames = custom == null ? new List<Game>() : custom.Where(g => g != null).ToList();
            foreach (Game g in _customGames)
            {
                g.Platform = "Custom";
                g.Source = "Custom";
                g.IsUri = false;
                if (string.IsNullOrEmpty(g.Id)) g.Id = "custom:" + Guid.NewGuid().ToString("N");
            }
            _games = Scanner.Deduplicate(_autoGames.Concat(_customGames));
        }

        private static T ReadJson<T>(string path) where T : class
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

        private static void WriteJson<T>(string path, T value)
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

        private void SaveCatalog() { WriteJson(AppLog.CatalogPath, _autoGames); }
        private void SaveCustom() { WriteJson(AppLog.CustomPath, _customGames); }

        // ---- window and scan ----

        private void Window_StateChanged(object sender, EventArgs e)
        {
            if (WindowFrame == null || MaxGlyph == null) return;
            if (_window.WindowState == WindowState.Maximized)
            {
                WindowFrame.Margin = new Thickness(7);
                WindowFrame.BorderThickness = new Thickness(0);
                MaxGlyph.Text = "\uE923";
            }
            else
            {
                WindowFrame.Margin = new Thickness(0);
                WindowFrame.BorderThickness = new Thickness(1);
                MaxGlyph.Text = "\uE922";
            }
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            await RunScanAsync();
        }

        private async void BtnRescan_Click(object sender, RoutedEventArgs e)
        {
            await RunScanAsync();
        }

        private async Task RunScanAsync()
        {
            if (_scanning) return;
            _scanning = true;
            BtnRescan.IsEnabled = false;
            RescanLabel.Text = "Scanning...";
            if (_games.Count == 0)
            {
                ShowEmptyState("\uE72C", "Scanning for games...", "Checking Steam, Epic, EA, GOG, Ubisoft, Battle.net, Xbox, and Roblox.");
            }
            try
            {
                List<Game> scanned = await Task.Run(new Func<List<Game>>(delegate { return Scanner.ScanAll(null); }));
                _scanning = false;
                _autoGames = scanned ?? new List<Game>();
                _games = Scanner.Deduplicate(_autoGames.Concat(_customGames));
                ApplySettingsToGames();
                SaveCatalog();
                RebuildNav();
                ApplyFilter();
                if (_games.Count == 0) ShowToast("Scan complete. No games found.", false);
                else ShowToast(string.Format(CultureInfo.InvariantCulture, "Scan complete. {0} {1} ready.", _games.Count, _games.Count == 1 ? "game" : "games"), false);
            }
            catch (Exception ex)
            {
                _scanning = false;
                AppLog.Error("scan", ex);
                ShowToast("Scan failed. " + ex.Message, true);
                if (_games.Count == 0) ShowEmptyState("\uE783", "Could not scan", "Use Add game to add a game by hand.");
            }
            finally
            {
                _scanning = false;
                BtnRescan.IsEnabled = true;
                RescanLabel.Text = "Rescan";
            }
        }

        // ---- sidebar ----

        private void RebuildNav()
        {
            NavPanel.Children.Clear();
            AddNavHeader("LIBRARY", new Thickness(10, 4, 0, 8));
            RadioButton all = AddNavItem("All games", "all", "\uE71D", Colors.Transparent, _games.Count);
            foreach (string cat in Classifier.Categories)
            {
                int count = _games.Count(g => string.Equals(g.Category, cat, StringComparison.OrdinalIgnoreCase));
                if (count > 0) AddNavItem(cat, "cat:" + cat, null, Ui.CategoryColor(cat), count);
    
            if (!_suppressNav) ShowProviderChips();
        }
            AddNavHeader("PLATFORMS", new Thickness(10, 18, 0, 8));
            var platforms = _games.GroupBy(g => g.Platform ?? "")
                .Select(grp => new { Name = grp.Key, Count = grp.Count() })
                .Where(p => p.Name.Length > 0)
                .OrderBy(p => Scanner.PlatformRank(p.Name)).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase);
            foreach (var p in platforms)
            {
                AddNavItem(p.Name, "plat:" + p.Name, null, Ui.PlatformColor(p.Name), p.Count);
            }
            RadioButton selected = all;
            foreach (object child in NavPanel.Children)
            {
                RadioButton rb = child as RadioButton;
                if (rb != null && string.Equals(Convert.ToString(rb.Tag, CultureInfo.InvariantCulture), _filterKey, StringComparison.Ordinal))
                {
                    selected = rb;
                    break;
                }
            }
            if (selected == all && _filterKey != "all") _filterKey = "all";
            _suppressNav = true;
            selected.IsChecked = true;
            _suppressNav = false;
        }

        private void AddNavHeader(string text, Thickness margin)
        {
            NavPanel.Children.Add(new TextBlock
            {
                Text = text, FontSize = 10.5, FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)_window.FindResource("Text8"), Margin = margin
            });
        }

        private RadioButton AddNavItem(string text, string key, string glyph, Color dotColor, int count)
        {
            RadioButton rb = new RadioButton();
            rb.Style = (Style)_window.FindResource("NavItem");
            rb.GroupName = "DeckNav";
            rb.Tag = key;
            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (glyph != null)
            {
                TextBlock icon = new TextBlock
                {
                    Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13,
                    VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left
                };
                BindNavForeground(icon);
                Grid.SetColumn(icon, 0);
                grid.Children.Add(icon);
            }
            else
            {
                Border dot = new Border
                {
                    Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5),
                    Background = Ui.BrushAlpha(dotColor, 255),
                    VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left
                };
                Grid.SetColumn(dot, 0);
                grid.Children.Add(dot);
            }
            TextBlock label = new TextBlock
            {
                Text = text, FontSize = 13, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            BindNavForeground(label);
            Grid.SetColumn(label, 1);
            grid.Children.Add(label);
            TextBlock countBlock = new TextBlock
            {
                Text = count.ToString(CultureInfo.InvariantCulture), FontSize = 11.5,
                Foreground = (Brush)_window.FindResource("Text7"), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 1, 0, 0)
            };
            Grid.SetColumn(countBlock, 2);
            grid.Children.Add(countBlock);
            rb.Content = grid;
            rb.Checked += Nav_Checked;
            NavPanel.Children.Add(rb);
            return rb;
        }

        private static void BindNavForeground(TextBlock block)
        {
            block.SetBinding(TextBlock.ForegroundProperty, new Binding("Foreground")
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(RadioButton), 1)
            });
        }

        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (_suppressNav) return;
            RadioButton rb = sender as RadioButton;
            if (rb == null) return;
            string key = rb.Tag as string;
            if (key == null || string.Equals(_filterKey, key, StringComparison.Ordinal)) return;
            _filterKey = key;
            LibraryScroll.ScrollToTop();
            ApplyFilter();
        }

        // ---- library view ----

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            SearchHint.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            ApplyFilter();
        }

        private List<Game> GetBaseFiltered()
        {
            IEnumerable<Game> q = _games;
            if (_filterKey != null && _filterKey.StartsWith("cat:", StringComparison.Ordinal))
            {
                string cat = _filterKey.Substring(4);
                q = q.Where(g => string.Equals(g.Category, cat, StringComparison.OrdinalIgnoreCase));
            }
            else if (_filterKey != null && _filterKey.StartsWith("plat:", StringComparison.Ordinal))
            {
                string plat = _filterKey.Substring(5);
                q = q.Where(g => string.Equals(g.Platform, plat, StringComparison.OrdinalIgnoreCase));
            }
            return q.OrderBy(g => Classifier.Rank(g.Category)).ThenBy(g => g.Title ?? "", StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static bool HasText(string text, string query)
        {
            return !string.IsNullOrEmpty(text) && text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void UpdateHeader(int baseCount, int visibleCount, string query)
        {
            string title = "All games";
            string description;
            if (_filterKey != null && _filterKey.StartsWith("cat:", StringComparison.Ordinal))
            {
                title = _filterKey.Substring(4);
                description = baseCount == 1 ? "1 game in this category" : baseCount.ToString(CultureInfo.InvariantCulture) + " games in this category";
            }
            else if (_filterKey != null && _filterKey.StartsWith("plat:", StringComparison.Ordinal))
            {
                title = _filterKey.Substring(5);
                description = baseCount == 1 ? "1 game on this platform" : baseCount.ToString(CultureInfo.InvariantCulture) + " games on this platform";
            }
            else
            {
                if (baseCount == 0) description = "No games found yet";
                else description = baseCount == 1 ? "1 game ready to play" : baseCount.ToString(CultureInfo.InvariantCulture) + " games ready to play";
            }
            PageTitle.Text = title;
            if (query.Length > 0)
                PageSubtitle.Text = string.Format(CultureInfo.InvariantCulture, "{0} of {1} match \"{2}\"", visibleCount, baseCount, query);
            else
                PageSubtitle.Text = description;
        }

        private void ShowEmptyState(string glyph, string title, string text)
        {
            EmptyGlyph.Text = glyph;
            EmptyTitle.Text = title;
            EmptyText.Text = text;
            EmptyGlyph.SetResourceReference(TextBlock.ForegroundProperty, glyph == "\uE72C" ? "AccentFore" : "Text6");
            EmptyPanel.Visibility = Visibility.Visible;
            GroupsPanel.Visibility = Visibility.Collapsed;
        }

        private Border BuildCard(Game game)
        {
            Color accent = Ui.CategoryColor(game.Category);
            Color platformColor = Ui.PlatformColor(game.Platform);
            SolidColorBrush borderHover = Ui.BrushAlpha(accent, 0x99);

            // Card: 16:9 cover in the top row, then a separate icon badge and the title in the body row.
            // Nothing is clipped or overlapped: the cover fills a 320x180 box, so the whole image is visible.
            Border card = new Border
            {
                Width = 320, MinHeight = 288,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
                Cursor = Cursors.Hand, Tag = game
            };
            card.SetResourceReference(Border.BackgroundProperty, "BgCard");
            card.SetResourceReference(Border.BorderBrushProperty, "LineNormal");
            AutomationProperties.SetName(card, game.Title);
            AutomationProperties.SetHelpText(card, "Show details for " + game.Title);

            Grid root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(180) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // The cover sits in a fixed 178 px box so the image never stretches when the card gets taller or wider.
            Border cover = new Border
            {
                Height = 178, CornerRadius = new CornerRadius(13, 13, 0, 0), Background = Ui.CoverBrush(game.Category),
                ClipToBounds = true, VerticalAlignment = VerticalAlignment.Top
            };
            Grid coverGrid = new Grid();
            BitmapSource coverImage = game.CoverImage;
            if (coverImage != null)
            {
                // UniformToFill keeps the cover's proportions and fills the full 318x178 area.
                coverGrid.Children.Add(new Image
                {
                    Source = coverImage, Stretch = Stretch.UniformToFill,
                    HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                    IsHitTestVisible = false
                });
            }
            else
            {
                // Fallback for games without bundled art: the old gradient cover with initials.
                coverGrid.Children.Add(new System.Windows.Shapes.Ellipse
                {
                    Width = 170, Height = 170, Fill = Ui.BrushAlpha(accent, 0x26),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, -72, -46, 0), IsHitTestVisible = false
                });
                coverGrid.Children.Add(new System.Windows.Shapes.Ellipse
                {
                    Width = 88, Height = 88, Fill = Ui.BrushAlpha(accent, 0x1C),
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(168, 0, 0, -36), IsHitTestVisible = false
                });
                coverGrid.Children.Add(new TextBlock
                {
                    Text = game.Initials, FontFamily = new FontFamily("Bahnschrift, Segoe UI"), FontWeight = FontWeights.SemiBold,
                    FontSize = 58, Foreground = Ui.BrushAlpha(Colors.White, 0x1F),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 12, 18, 0), IsHitTestVisible = false
                });
            }
            string sizeText = game.SizeText;
            if (!string.IsNullOrEmpty(sizeText))
            {
                Border chip = new Border
                {
                    Background = (Brush)_window.FindResource("CoverChipBg"), CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(8, 4, 8, 4), HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 12, 12, 0), IsHitTestVisible = false
                };
                chip.Child = new TextBlock { Text = sizeText, FontSize = 11, Foreground = (Brush)_window.FindResource("CoverChipText") };
                coverGrid.Children.Add(chip);
            }
            cover.Child = coverGrid;
            Grid.SetRow(cover, 0);
            root.Children.Add(cover);

            Grid body = new Grid { Margin = new Thickness(14, 14, 12, 12) };
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Small icon badge next to the title. It sits fully inside the card body, not on the cover.
            Grid titleRow = new Grid();
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border badge = new Border
            {
                Width = 48, Height = 48, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false
            };
            badge.SetResourceReference(Border.BackgroundProperty, "BgBadge");
            badge.SetResourceReference(Border.BorderBrushProperty, "LineBadge");
            BitmapSource badgeImage = game.ArtBadge;
            if (badgeImage != null)
            {
                badge.Child = new Image
                {
                    Source = badgeImage, Width = 32, Height = 32, Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                };
            }
            else if (game.IconImage != null)
            {
                badge.Child = new Image
                {
                    Source = game.IconImage, Width = 30, Height = 30, Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                };
            }
            else
            {
                badge.Child = new TextBlock
                {
                    Text = game.Initials, FontFamily = new FontFamily("Bahnschrift, Segoe UI"), FontSize = 15,
                    FontWeight = FontWeights.SemiBold, Foreground = Ui.BrushAlpha(accent, 255),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                };
            }
            titleRow.Children.Add(badge);

            TextBlock titleText = new TextBlock
            {
                Text = game.Title, FontSize = 15, FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(11, 0, 0, 0), ToolTip = game.Title
            };
            titleText.SetResourceReference(TextBlock.ForegroundProperty, "Text2");
            Grid.SetColumn(titleText, 1);
            titleRow.Children.Add(titleText);
            Grid.SetRow(titleRow, 0);
            body.Children.Add(titleRow);

            Grid bottom = new Grid { VerticalAlignment = VerticalAlignment.Center };
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Border pill = new Border
            {
                Background = Ui.BrushAlpha(platformColor, 0x24), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 4, 8, 4), HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            StackPanel pillPanel = new StackPanel { Orientation = Orientation.Horizontal };
            pillPanel.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 6, Height = 6, Fill = Ui.BrushAlpha(platformColor, 255),
                Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center
            });
            pillPanel.Children.Add(new TextBlock
            {
                Text = game.Platform, FontSize = 10.5, FontWeight = FontWeights.SemiBold,
                Foreground = Ui.BrushAlpha(platformColor, 255), VerticalAlignment = VerticalAlignment.Center
            });
            pill.Child = pillPanel;
            bottom.Children.Add(pill);

            Button play = new Button
            {
                Style = (Style)_window.FindResource("PlayButton"), Content = "\uE768", Tag = game,
                ToolTip = "Play " + game.Title
            };
            play.Click += Card_Click;
            Grid.SetColumn(play, 1);
            bottom.Children.Add(play);
            Grid.SetRow(bottom, 1);
            body.Children.Add(bottom);
            Grid.SetRow(body, 1);
            root.Children.Add(body);
            card.Child = root;

            card.MouseEnter += delegate { card.SetResourceReference(Border.BackgroundProperty, "BgCardHover"); card.BorderBrush = borderHover; };
            card.MouseLeave += delegate { card.SetResourceReference(Border.BackgroundProperty, "BgCard"); card.SetResourceReference(Border.BorderBrushProperty, "LineNormal"); };
            card.MouseLeftButtonUp += Card_Click;

            // Keep the last test result on the card for local checks. Nothing is written to disk.
            card.MouseLeftButtonDown += delegate
            {
                // Push the card down a little while the mouse button is held.
                card.RenderTransform = new TranslateTransform(0, 2);
                card.Opacity = 0.94;
            };
            card.MouseLeftButtonUp += delegate { card.RenderTransform = Transform.Identity; card.Opacity = 1; };
            card.LostMouseCapture += delegate { card.RenderTransform = Transform.Identity; card.Opacity = 1; };

            ContextMenu menu = new ContextMenu
            {
                Background = (Brush)_window.FindResource("BgDialog"), Foreground = (Brush)_window.FindResource("Text2"),
                BorderBrush = (Brush)_window.FindResource("LineMenu"), BorderThickness = new Thickness(1),
                Padding = new Thickness(4), HasDropShadow = false
            };
            MenuItem openItem = new MenuItem
            {
                Header = "Details", Tag = game, Foreground = (Brush)_window.FindResource("Text2"),
                Background = Brushes.Transparent, FontSize = 12.5, Padding = new Thickness(8, 5, 12, 5)
            };
            openItem.Click += delegate { Game g = openItem.Tag as Game; if (g != null) ShowDetail(g); };
            menu.Items.Add(openItem);
            if (game.IsCustom)
            {
                MenuItem removeItem = new MenuItem
                {
                    Header = "Remove from library", Tag = game, Foreground = Ui.Brush("#FF8A7A"),
                    Background = Brushes.Transparent, FontSize = 12.5, Padding = new Thickness(8, 5, 12, 5)
                };
                removeItem.Click += RemoveCustom_Click;
                menu.Items.Add(removeItem);
            }
            card.ContextMenu = menu;
            return card;
        }

        // ---- settings, theme, layout ----

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_closeToExit)
            {
                _toastTimer.Stop();
                Tray.Hide();
                return;
            }
            CommitGlobalArgs();
            _toastTimer.Stop();
            Tray.Hide();
            Application.Current.Shutdown();
        }

        private void SaveSettings()
        {
            if (_settings == null) return;
            _settings.Save(AppLog.SettingsPath);
        }

        private void ApplySettingsToGames()
        {
            foreach (Game g in _games.Concat(_customGames))
            {
                string mode, options;
                g.LaunchMode = _settings.GameModes.TryGetValue(g.Id ?? "", out mode) && AppText.IsMode(mode) ? mode : "default";
                g.LaunchOptions = _settings.GameOptions.TryGetValue(g.Id ?? "", out options) ? options ?? "" : "";
            }
        }

        private void SetTheme(string theme)
        {
            if (theme != "light") theme = "dark";
            _settings.Theme = theme;
            ThemeManager.Apply(_window, theme);
            UpdateThemeControls();
            SaveSettings();
        }

        private void UpdateThemeControls()
        {
            ThemeLight.Tag = _settings.Theme == "light" ? "Active" : "Idle";
            ThemeDark.Tag = _settings.Theme == "light" ? "Idle" : "Active";
            foreach (Button tb in new Button[] { ThemeDark, ThemeLight })
            {
                if (tb == null) continue;
                bool on = (string)tb.Tag == "Active";
                tb.SetResourceReference(Control.ForegroundProperty, on ? "Text1" : "Text5");
            }
            // Tag tells each theme button its current state: the active button is the pressed look, the other is plain.

            _loadingSettings = false;
        }

        private void ClearProvider()
        {
            _suppressNav = true;
            _filterKey = "all";
            _suppressNav = false;
            RebuildNav();
            LibraryScroll.ScrollToTop();
            ApplyFilter();
            ShowProviderChips();
            SettingsNote.Text = "Showing games from all providers.";
        }

        private void CommitGlobalArgs()
        {
            if (_loadingSettings || GlobalArgsBox == null) return;
            string value = (GlobalArgsBox.Text ?? "").Trim();
            if (string.Equals(value, _settings.GlobalOptions ?? "", StringComparison.Ordinal)) return;
            _settings.GlobalOptions = value;
            SaveSettings();
            SettingsNote.Text = value.Length > 0 ? "Options saved. They apply to games that have no options of their own." : "Global options cleared.";
        }

        // ---- key handling and the dialogs ----

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (AppState.DetailOpen)
            {
                if (e.Key == Key.Escape) { HideDetail(); e.Handled = true; }
                return;
            }
            if (AppState.SettingsOpen)
            {
                if (e.Key == Key.Escape) { HideSettingsOverlay(); e.Handled = true; }
                return;
            }
            bool overlayOpen = AddOverlay.Visibility == Visibility.Visible;
            if (e.Key == Key.Escape && overlayOpen)
            {
                HideAddOverlay();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && overlayOpen && !(Keyboard.FocusedElement is Button))
            {
                TrySaveCustom();
                e.Handled = true;
            }
            else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
                e.Handled = true;
            }
        }

        private void Overlay_BackgroundDown(object sender, MouseButtonEventArgs e)
        {
            if (!ReferenceEquals(e.OriginalSource, sender)) return;
            if (ReferenceEquals(sender, DetailOverlay)) HideDetail();
            else if (ReferenceEquals(sender, SettingsOverlay)) { CommitGlobalArgs(); HideSettingsOverlay(); }
            else if (ReferenceEquals(sender, AddOverlay)) HideAddOverlay();
            e.Handled = true;
        }

        private void InnerScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            // Find the ScrollViewer that holds this control and scroll it. This keeps the inner details text scrollable.
            DependencyObject d = sender as DependencyObject;
            while (d != null)
            {
                ScrollViewer sv = d as ScrollViewer;
                if (sv != null)
                {
                    sv.ScrollToVerticalOffset(sv.VerticalOffset - Math.Sign(e.Delta) * 64);
                    e.Handled = true;
                    return;
                }
                d = VisualTreeHelper.GetParent(d);
            }
        }

        private void ShowSettingsOverlay()
        {
            FillSettingsOverlay();
            SettingsNote.Text = "Changes are saved as you go.";
            SettingsOverlay.Visibility = Visibility.Visible;
            AppState.SettingsOpen = true;
            FitSettingsCard();
            SettingsCard.UpdateLayout();
        }

        private void FitSettingsCard()
        {
            // The card grows with the window: all options show at once on a normal window, and the content scrolls on a small one.
            double h = _window.ActualHeight > 0 ? _window.ActualHeight : 820;
            SettingsCard.MaxHeight = Math.Max(420, Math.Min(760, h - 24));
        }

        private void HideSettingsOverlay()
        {
            if (!AppState.SettingsOpen) return;
            CommitGlobalArgs();
            SettingsOverlay.Visibility = Visibility.Collapsed;
            AppState.SettingsOpen = false;
        }

        private RadioButton MakeOption(string text, string group, string value, bool checkedValue)
        {
            RadioButton rb = new RadioButton();
            rb.Style = (Style)_window.FindResource("OptionButton");
            rb.GroupName = group;
            rb.Content = text;
            rb.Tag = value;
            rb.IsChecked = checkedValue;
            rb.Margin = new Thickness(0, 0, 8, 8);
            return rb;
        }

        private void FillSettingsOverlay()
        {
            _loadingSettings = true;
            try
            {
                ShowProviderChips();

                // Sort
                SortPanel.Children.Clear();
                AddSortOption("Category", "category");
                AddSortOption("Name", "name");
                AddSortOption("Provider", "provider");
                AddSortOption("Size", "size");

                // Layout
                LayoutPanel.Children.Clear();
                AddLayoutOption("Grid", false);
                AddLayoutOption("List", true);

                // Default launch mode
                DefaultModePanel.Children.Clear();
                AddModeOption("Default", "default");
                AddModeOption("Windowed", "windowed");
                AddModeOption("Borderless", "borderless");
                AddModeOption("Fullscreen", "fullscreen");

                GlobalArgsBox.Text = _settings.GlobalOptions ?? "";
                ChkMinimize.IsChecked = _settings.MinimizeToTray;
                ChkBorderlessMax.IsChecked = _settings.BorderlessStretch;
                UpdateThemeControls();
            }
            finally { _loadingSettings = false; }
        }

        // Provider chips in the library header: one click shows only games from that store.
        private void ShowProviderChips()
        {
            bool loading = _loadingSettings;
            _loadingSettings = true;
            try
            {
                ProviderPanel.Children.Clear();
                var platforms = Scanner.PlatformList(_games);
                ProviderPanel.Children.Add(MakeProviderChip("All", "all", null, _filterKey == "all"));
                foreach (var p in platforms)
                {
                    ProviderPanel.Children.Add(MakeProviderChip(p.Name, "plat:" + p.Name, Ui.PlatformColor(p.Name), _filterKey == "plat:" + p.Name));
                }
                if (platforms.Count == 0)
                {
                    TextBlock none = new TextBlock { Text = "Platforms show up here after a scan finds games.", FontSize = 11.5, Foreground = (Brush)_window.FindResource("Text5"), Margin = new Thickness(0, 0, 0, 4) };
                    ProviderPanel.Children.Add(none);
                }
                BtnClearProvider.Visibility = _filterKey != "all" ? Visibility.Visible : Visibility.Collapsed;
            }
            finally { _loadingSettings = loading; }
        }

        private RadioButton MakeProviderChip(string text, string key, Color? color, bool selected)
        {
            RadioButton rb = new RadioButton();
            rb.Style = (Style)_window.FindResource("OptionButton");
            rb.GroupName = "ProviderChips";
            rb.Tag = key;
            rb.IsChecked = selected;
            rb.Height = 30;
            rb.MinWidth = 0;
            rb.Padding = new Thickness(11, 0, 11, 0);
            rb.FontSize = 11.5;
            rb.Margin = new Thickness(0, 0, 7, 0);
            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal };
            if (color.HasValue)
            {
                sp.Children.Add(new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = new SolidColorBrush(color.Value), Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center });
            }
            sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            rb.Content = sp;
            rb.Click += delegate { ApplyProviderChip(key); };
            return rb;
        }

        private void ApplyProviderChip(string key)
        {
            if (_loadingSettings) return;
            _suppressNav = true;
            _filterKey = key;
            _suppressNav = false;
            RebuildNav();
            LibraryScroll.ScrollToTop();
            ApplyFilter();
            ShowProviderChips();
            SettingsNote.Text = key == "all" ? "Showing games from all providers." : "Showing only " + key.Substring(5) + " games.";
        }

        private void AddSortOption(string text, string value)
        {
            RadioButton rb = MakeOption(text, "SortChoice", value, string.Equals(_settings.SortMode, value, StringComparison.Ordinal));
            rb.Click += delegate
            {
                if (_loadingSettings || _settings.SortMode == value) return;
                _settings.SortMode = value;
                SaveSettings();
                LibraryScroll.ScrollToTop();
                ApplyFilter();
                SettingsNote.Text = "Sort: " + text + ".";
            };
            SortPanel.Children.Add(rb);
        }

        private void AddLayoutOption(string text, bool list)
        {
            RadioButton rb = MakeOption(text, "LayoutChoice", list ? "list" : "grid", _settings.ListLayout == list);
            rb.Click += delegate
            {
                if (_loadingSettings || _settings.ListLayout == list) return;
                _settings.ListLayout = list;
                SaveSettings();
                ApplyFilter();
                SettingsNote.Text = list ? "Layout: one card per row." : "Layout: cards flow left to right.";
            };
            LayoutPanel.Children.Add(rb);
        }

        private void AddModeOption(string text, string value)
        {
            RadioButton rb = MakeOption(text, "DefaultModeChoice", value, string.Equals(_settings.DefaultMode, value, StringComparison.Ordinal));
            rb.Click += delegate
            {
                if (_loadingSettings || _settings.DefaultMode == value) return;
                _settings.DefaultMode = value;
                SaveSettings();
                SettingsNote.Text = value == "default" ? "Games start the normal way unless a game has its own mode." : "Games without their own mode start as " + text.ToLowerInvariant() + ".";
            };
            DefaultModePanel.Children.Add(rb);
        }

        // ---- game details panel ----

        private void ShowDetail(Game game)
        {
            if (game == null) return;
            _detailGame = game;
            FillDetail(game);
            DetailOverlay.Visibility = Visibility.Visible;
            AppState.DetailOpen = true;
        }

        private void HideDetail()
        {
            if (!AppState.DetailOpen) return;
            CommitDetailArgs();
            DetailOverlay.Visibility = Visibility.Collapsed;
            AppState.DetailOpen = false;
            _detailGame = null;
        }

        private void FillDetail(Game game)
        {
            _loadingSettings = true;
            try
            {
                Color platform = Ui.PlatformColor(game.Platform);
                BitmapSource cover = game.CoverImage;
                DetailCoverHost.Children.Clear();
                DetailCoverHost.Background = Ui.CoverBrush(game.Category);
                if (cover != null)
                {
                    DetailCoverHost.Children.Add(new Image
                    {
                        Source = cover, Stretch = Stretch.UniformToFill,
                        HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, IsHitTestVisible = false
                    });
                }
                else
                {
                    DetailCoverHost.Children.Add(new TextBlock
                    {
                        Text = game.Initials, FontFamily = new FontFamily("Bahnschrift, Segoe UI"), FontWeight = FontWeights.SemiBold,
                        FontSize = 110, Foreground = Ui.BrushAlpha(Colors.White, 0x24), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                    });
                }
                DetailPill.Background = Ui.BrushAlpha(platform, 0x33);
                DetailPillDot.Fill = new SolidColorBrush(platform);
                DetailPillText.Text = game.Platform;
                DetailPillText.Foreground = new SolidColorBrush(platform);
                DetailCategory.Text = (game.Category ?? "").ToUpperInvariant();
                DetailTitle.Text = game.Title;
                DetailTagline.Text = Descriptions.For(game);
                string size = game.SizeText;
                DetailSize.Text = string.IsNullOrEmpty(size) ? "" : size + " on disk";
                DetailDescription.Text = BuildDetailLines(game);

                string mode = string.IsNullOrEmpty(game.LaunchMode) ? "default" : game.LaunchMode;
                if (!AppText.IsMode(mode)) mode = "default";
                UpdateModeButtons(mode);
                DetailArgsBox.Text = game.LaunchOptions ?? "";
                UpdateModeNote(mode);
                ShowPlanNote(game, mode);
                DetailArgsNote.Text = "Extra options for this game only. They are added when the game starts. Press Enter to apply.";
            }
            finally { _loadingSettings = false; }
        }

        private string BuildDetailLines(Game game)
        {
            string target = game.LaunchTarget ?? "";
            string startText;
            if (game.IsUri) startText = "Starts with the " + game.Platform + " launcher.";
            else if (target.Length > 0) startText = "Starts from " + target + ".";
            else startText = "GameDeck did not find the game file yet. Use Rescan or Add game.";
            List<string> facts = new List<string>();
            if (!string.IsNullOrEmpty(game.Platform)) facts.Add(game.Platform + " library");
            if (!string.IsNullOrEmpty(game.Category)) facts.Add(game.Category + " genre");
            if (!string.IsNullOrEmpty(game.SizeText)) facts.Add(game.SizeText + " on disk");
            return facts.Count > 0 ? startText + "\n" + string.Join("  \u00B7  ", facts.ToArray()) : startText;        }

        private void SetGameMode(string mode)
        {
            if (_detailGame == null) return;
            Game game = _detailGame;
            if (mode == "default")
            {
                _settings.GameModes.Remove(game.Id ?? "");
                game.LaunchMode = "default";
            }
            else
            {
                _settings.GameModes[game.Id ?? ""] = mode;
                game.LaunchMode = mode;
            }
            SaveSettings();
            UpdateModeNote(mode);
            UpdateModeButtons(mode);
            if (mode != "default") ShowPlanNote(game, EffectiveMode(game));
        }

        private void UpdateModeButtons(string mode)
        {
            ModeDefault.Tag = mode == "default" ? "Active" : "Idle";
            ModeWindowed.Tag = mode == "windowed" ? "Active" : "Idle";
            ModeBorderless.Tag = mode == "borderless" ? "Active" : "Idle";
            ModeFullscreen.Tag = mode == "fullscreen" ? "Active" : "Idle";
        }

        // Shows what the game start will do for this game now: which options the mode adds, or that borderless is not ready.
        private void ShowPlanNote(Game game, string mode)
        {
            try
            {
                // Use the same mode as the start uses: for example borderless without the stretch switch starts the normal way.
                string eff = mode;
                if (mode == "borderless" && !_settings.BorderlessStretch)
                {
                    string key = ArtLoader.KeyForGame(game);
                    bool hasOwn = key == "steam-236390" || key == "steam-552990";
                    if (!hasOwn) eff = "default";
                }
                string global = (_settings.GlobalOptions ?? "").Trim();
                string own = (game.LaunchOptions ?? "").Trim();
                string extra = own.Length > 0 ? own : global;
                LaunchPlan preview = Launcher.Build(game, eff, extra);
                if (eff == "default" && mode == "borderless")
                {
                    DetailModeNote.Text = "Borderless is not on for this game: turn on Borderless stretch in Settings. GameDeck will start it the normal way.";
                    return;
                }
                if (!string.IsNullOrEmpty(preview.Note)) DetailModeNote.Text = preview.Note;
            }
            catch { }
        }

        private void UpdateModeNote(string mode)
        {
            string text;
            if (mode == "default")
            {
                text = _settings.DefaultMode == "default"
                    ? "Normal start. Pick Windowed, Borderless, or Fullscreen to change it for this game."
                    : "Uses the launch default: " + AppText.ModeLabel(_settings.DefaultMode).ToLowerInvariant() + ".";
            }
            else if (mode == "windowed")
            {
                text = "Starts in a window. GameDeck adds the window options that fit this game: -windowed, -sw, -w, -h.";
            }
            else if (mode == "borderless")
            {
                text = "Borderless fullscreen. GameDeck uses the game's own borderless setting if it has one, or adds -windowed after start and removes the frame.";
            }
            else
            {
                text = "Fullscreen. GameDeck uses the game's own fullscreen setting if it has one, or adds -fullscreen.";
            }
            DetailModeNote.Text = text;
        }

        private void CommitDetailArgs()
        {
            if (_loadingSettings || _detailGame == null) return;
            string value = (DetailArgsBox.Text ?? "").Trim();
            if (string.Equals(value, _detailGame.LaunchOptions ?? "", StringComparison.Ordinal)) return;
            if (value.Length == 0) _settings.GameOptions.Remove(_detailGame.Id ?? "");
            else _settings.GameOptions[_detailGame.Id ?? ""] = value;
            _detailGame.LaunchOptions = value;
            SaveSettings();
            DetailArgsNote.Text = value.Length == 0 ? "Extra options cleared for this game." : "Saved. These options are added when this game starts.";
        }

        // ---- launch ----

        private string EffectiveMode(Game game)
        {
            string mode = game.LaunchMode;
            if (!AppText.IsMode(mode)) mode = _settings.DefaultMode;
            if (!AppText.IsMode(mode)) return "default";
            if (mode == "borderless" && !_settings.BorderlessStretch)
            {
                // Games with their own borderless setting always work. The frame stretch needs the switch in Settings.
                string key = ArtLoader.KeyForGame(game);
                if (key == "steam-236390" || key == "steam-552990") return "borderless";
                if (key == "steam-686810" && !game.IsUri) return "borderless";
                return "default";
            }
            return mode;
        }

        private void LaunchGame(Game game, LaunchPlan plan)
        {
            int now = Environment.TickCount;
            if (string.Equals(_lastLaunchId, game.Id, StringComparison.Ordinal) && unchecked(now - _lastLaunchTick) < 600) return;
            try
            {
                game.LastPlan = plan;
                game.LastMode = plan.LaunchMode ?? "";
                LaunchPlan run = plan;
                if (plan.Borderless && plan.Start != null && !plan.Start.UseShellExecute)
                {
                    // The borderless stretch runs after the game starts: wait for its window, then change the frame.
                    ProcessStartInfo psi = plan.Start;
                    string title = game.Title;
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try
                        {
                            Process p = StartTracked(psi);
                            if (p == null) return;
                            string note = FrameStretch.Borderless(p, title);
                            if (note.Length > 0) AppLog.Error("borderless note", new Exception(note));
                        }
                        catch (Exception ex) { AppLog.Error("borderless", ex); }
                    });
                }
                else
                {
                    Launcher.StartWatch(game, plan);
                }
                _lastLaunchId = game.Id;
                _lastLaunchTick = now;
                string mode = EffectiveMode(game);
                string msg = "Launching " + game.Title + "...";
                if (mode != "default") msg = "Launching " + game.Title + " (" + AppText.ModeLabel(mode).ToLowerInvariant() + ").";
                ShowToast(msg, false);
                if (!string.IsNullOrEmpty(plan.Note)) ShowToastLater(plan.Note, false);
                if (_settings.MinimizeToTray) MinimizeToTray();
            }
            catch (Exception ex)
            {
                AppLog.Error("launch " + game.Title, ex);
                ShowToast("Could not launch " + game.Title + ". " + ex.Message, true);
            }
        }

        private static Process StartTracked(ProcessStartInfo psi)
        {
            if (psi == null) return null;
            if (psi.UseShellExecute)
            {
                Process.Start(psi);
                return null;
            }
            if (!File.Exists(psi.FileName)) return null;
            psi.UseShellExecute = false;
            return Process.Start(psi);
        }

        private void ShowToastLater(string message, bool isError)
        {
            DispatcherTimer t = new DispatcherTimer();
            t.Interval = TimeSpan.FromMilliseconds(1800);
            t.Tick += delegate { t.Stop(); ShowToast(message, isError); };
            t.Start();
        }

        private void MinimizeToTray()
        {
            try
            {
                if (!_trayShown)
                {
                    _trayShown = true;
                    Tray.Show(RestoreFromTray);
                }
                _window.Hide();
            }
            catch (Exception ex) { AppLog.Error("tray", ex); }
        }

        private void RestoreFromTray()
        {
            _window.Dispatcher.BeginInvoke(new Action(delegate
            {
                _window.Show();
                if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
                _window.Activate();
            }));
        }

        // ---- library view ----

        private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (e.WidthChanged) RelayoutCards(false);
            if (e.HeightChanged && AppState.SettingsOpen) FitSettingsCard();
        }

        private double AvailableWidth()
        {
            // Card area = window width - sidebar (228) - page margins (30 + 14) - scrollbar (20).
            double w = _window.ActualWidth;
            if (double.IsNaN(w) || w <= 0) w = _window.Width;
            return Math.Max(340, w - 228 - 30 - 14 - 20);
        }

        private List<Game> SortGames(List<Game> list)
        {
            switch (_settings.SortMode ?? "category")
            {
                case "name": return list.OrderBy(g => g.Title ?? "", StringComparer.OrdinalIgnoreCase).ToList();
                case "provider": return list.OrderBy(g => Scanner.PlatformRank(g.Platform)).ThenBy(g => g.Title ?? "", StringComparer.OrdinalIgnoreCase).ToList();
                case "size": return list.OrderByDescending(g => g.SizeBytes).ThenBy(g => g.Title ?? "", StringComparer.OrdinalIgnoreCase).ToList();
                default: return list.OrderBy(g => Classifier.Rank(g.Category)).ThenBy(g => g.Title ?? "", StringComparer.OrdinalIgnoreCase).ToList();
            }
        }

        private const string AllLabel = "\u0001all";

        private void ApplyFilter()
        {
            string query = (SearchBox.Text ?? "").Trim();
            List<Game> baseList = GetBaseFiltered();
            List<Game> visible = query.Length == 0 ? baseList : baseList.Where(g =>
                HasText(g.Title, query) || HasText(g.Platform, query) || HasText(g.Category, query)).ToList();
            UpdateHeader(baseList.Count, visible.Count, query);
            GroupsPanel.Children.Clear();
            _shownRows.Clear();
            _gridWraps = null;
            if (visible.Count == 0)
            {
                if (_games.Count == 0 && _scanning)
                    ShowEmptyState("\uE72C", "Scanning for games...", "Checking Steam, Epic, EA, GOG, Ubisoft, Battle.net, Xbox, and Roblox.");
                else if (_games.Count == 0)
                    ShowEmptyState("\uE7FC", "No games found yet", "Scan finished. Use Add game to add one by hand.");
                else if (query.Length > 0)
                    ShowEmptyState("\uE721", "No matches for \"" + query + "\"", "Try another name, platform, or category.");
                else
                    ShowEmptyState("\uE7FC", "Nothing in this view", "Pick another filter from the sidebar or the settings menu.");
                return;
            }
            EmptyPanel.Visibility = Visibility.Collapsed;
            GroupsPanel.Visibility = Visibility.Visible;
            List<string> groupNames = new List<string>();
            if ((_settings.SortMode ?? "category") == "category")
            {
                foreach (string cat in Classifier.Categories)
                {
                    if (visible.Any(g => string.Equals(g.Category, cat, StringComparison.OrdinalIgnoreCase))) groupNames.Add(cat);
                }
            }
            else groupNames.Add(AllLabel);
            List<WrapPanel> wraps = new List<WrapPanel>();
            foreach (string name in groupNames)
            {
                List<Game> items = name == AllLabel
                    ? SortGames(visible)
                    : SortGames(visible.Where(g => string.Equals(g.Category, name, StringComparison.OrdinalIgnoreCase)).ToList());
                if (items.Count == 0) continue;
                WrapPanel wrap;
                GroupsPanel.Children.Add(BuildGroup(name, items, out wrap));
                wraps.Add(wrap);
                _shownRows.Add(items);
            }
            _gridWraps = wraps.ToArray();
            _lastLayoutWidth = -1;
            // Lay out now with the current width. A later Loaded pass repeats it once the window has a real size.
            RelayoutCards(false);
            _window.Dispatcher.BeginInvoke(new Action(delegate { RelayoutCards(false); }), DispatcherPriority.Loaded);
        }

        private void RelayoutCards(bool force)
        {
            if (_gridWraps == null || _gridWraps.Length == 0) return;
            double w = AvailableWidth();
            bool list = _settings.ListLayout;
            if (!force && Math.Abs(w - _lastLayoutWidth) < 0.5 && list == _planList) return;
            _lastLayoutWidth = w;
            _planList = list;
            double stairColsW = w;
            for (int gi = 0; gi < _gridWraps.Length; gi++)
            {
                List<Game> items = _shownRows[gi];
                EnsureCards((WrapPanel)_gridWraps[gi], items);
                PlaceCards((WrapPanel)_gridWraps[gi], items.Count, w, list);
            }
        }

        private void EnsureCards(WrapPanel wrap, List<Game> items)
        {
            if (wrap.Children.Count == items.Count)
            {
                bool same = true;
                for (int i = 0; i < items.Count; i++)
                {
                    Border b = wrap.Children[i] as Border;
                    if (b == null || !ReferenceEquals(b.Tag, items[i])) { same = false; break; }
                }
                if (same) return;
            }
            wrap.Children.Clear();
            foreach (Game game in items) wrap.Children.Add(BuildCard(game));
        }

        private void PlaceCards(WrapPanel wrap, int count, double w, bool list)
        {
            if (count == 0) return;
            GridPlan plan = CardLayout.Plan(count, w, list);
            int cols = plan.Columns;
            int row = 0;
            int col = 0;
            foreach (GridRow planRow in plan.Rows)
            {
                for (int i = 0; i < planRow.Widths.Count; i++)
                {
                    if (row >= wrap.Children.Count) break;
                    FrameworkElement card = wrap.Children[row] as FrameworkElement;
                    if (card == null) { row++; continue; }
                    double width = planRow.Widths[i] + (list ? 4 : 0);
                    double right = list ? 12 : (i == planRow.Widths.Count - 1 ? 0 : CardLayout.RowGap);
                    card.Width = width;
                    card.Margin = new Thickness(0, 0, right, CardLayout.RowGap);
                    card.InvalidateMeasure();
                    col++;
                    row++;
                }
                col = 0;
            }
        }

        private FrameworkElement BuildGroup(string category, List<Game> games, out WrapPanel wrap)
        {
            string label = category == AllLabel ? "All games" : category;
            StackPanel group = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
            StackPanel left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 0, 10) };
            if (category != AllLabel)
            {
                left.Children.Add(new Border
                {
                    Width = 8, Height = 8, CornerRadius = new CornerRadius(2),
                    Background = Ui.BrushAlpha(Ui.CategoryColor(category), 255),
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 9, 0)
                });
            }
            TextBlock headerTitle = new TextBlock
            {
                Text = label, FontFamily = new FontFamily("Bahnschrift, Segoe UI"), FontSize = 16.5,
                FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center
            };
            headerTitle.SetResourceReference(TextBlock.ForegroundProperty, "Text1");
            left.Children.Add(headerTitle);
            TextBlock headerCount = new TextBlock
            {
                Text = games.Count.ToString(CultureInfo.InvariantCulture), FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 2, 0, 0)
            };
            headerCount.SetResourceReference(TextBlock.ForegroundProperty, "Text6");
            left.Children.Add(headerCount);
            group.Children.Add(left);
            wrap = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
            group.Children.Add(wrap);
            return group;
        }
        // ---- launch and context menu ----

        private void Card_Click(object sender, RoutedEventArgs e)
        {
            FrameworkElement element = sender as FrameworkElement;
            if (element == null) return;
            Game game = element.Tag as Game;
            if (game == null) return;
            if (sender is Button)
            {
                // Play button on the card.
                e.Handled = true;
                LaunchGame(game);
                return;
            }
            // MouseLeftButtonUp bubbles from the Play button too. Ignore it there.
            if (IsInsidePlayButton(e.OriginalSource as DependencyObject, element)) return;
            ShowDetail(game);
        }

        private static bool IsInsidePlayButton(DependencyObject source, FrameworkElement card)
        {
            while (source != null && !ReferenceEquals(source, card))
            {
                if (source is Button) return true;
                source = VisualTreeHelper.GetParent(source);
            }
            return false;
        }

        private static string CombineArgs(string a, string b)
        {
            if (string.IsNullOrEmpty(a)) return b ?? "";
            if (string.IsNullOrEmpty(b)) return a;
            return a.Trim() + " " + b.Trim();
        }

        private void LaunchGame(Game game)
        {
            if (game == null) return;
            string mode = EffectiveMode(game);
            string global = (_settings.GlobalOptions ?? "").Trim();
            string own = (game.LaunchOptions ?? "").Trim();
            string extra = own.Length > 0 ? own : global;
            if (own.Length > 0 && global.Length > 0) extra = CombineArgs(own, global);
            LaunchPlan plan = Launcher.Build(game, mode, extra);
            LaunchGame(game, plan);
        }


        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            MenuItem item = sender as MenuItem;
            if (item == null) return;
            Game game = item.Tag as Game;
            if (game == null) return;
            try
            {
                if (string.IsNullOrEmpty(game.InstallDir) || !Directory.Exists(game.InstallDir))
                {
                    ShowToast("The game folder was not found.", true);
                    return;
                }
                System.Diagnostics.ProcessStartInfo info = new System.Diagnostics.ProcessStartInfo();
                info.FileName = "explorer.exe";
                info.Arguments = "\"" + game.InstallDir + "\"";
                info.UseShellExecute = true;
                System.Diagnostics.Process.Start(info);
            }
            catch (Exception ex)
            {
                AppLog.Error("open folder", ex);
                ShowToast("Could not open the folder. " + ex.Message, true);
            }
        }

        private void RemoveCustom_Click(object sender, RoutedEventArgs e)
        {
            MenuItem item = sender as MenuItem;
            if (item == null) return;
            Game game = item.Tag as Game;
            if (game == null) return;
            _customGames.RemoveAll(g => string.Equals(g.Id, game.Id, StringComparison.Ordinal));
            SaveCustom();
            _games = Scanner.Deduplicate(_autoGames.Concat(_customGames));
            RebuildNav();
            ApplyFilter();
            ShowToast("Removed " + game.Title + " from your library.", false);
        }

        // ---- add game dialog ----


        private void BtnAdd_Click(object sender, RoutedEventArgs e) { ShowAddOverlay(); }

        private void ShowAddOverlay()
        {
            CustomNameBox.Text = "";
            CustomPathBox.Text = "";
            _categoryIndex = 0;
            CategoryLabel.Text = Classifier.Categories[_categoryIndex];
            AddOverlay.Visibility = Visibility.Visible;
            Keyboard.Focus(CustomNameBox);
        }

        private void HideAddOverlay()
        {
            AddOverlay.Visibility = Visibility.Collapsed;
            Keyboard.Focus(SearchBox);
        }

        private void BtnBrowse_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dialog = new OpenFileDialog();
            dialog.Title = "Choose a game file";
            dialog.Filter = "Game files (*.exe)|*.exe|All files (*.*)|*.*";
            dialog.CheckFileExists = true;
            dialog.Multiselect = false;
            bool? result = dialog.ShowDialog(_window);
            if (result == true)
            {
                CustomPathBox.Text = dialog.FileName;
                if (string.IsNullOrWhiteSpace(CustomNameBox.Text))
                {
                    string name = Path.GetFileNameWithoutExtension(dialog.FileName);
                    CustomNameBox.Text = CleanTitle(Regex.Replace(name, "[_]+", " "));
                }
            }
        }

        private static string CleanTitle(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string t = Regex.Replace(text, "[\\u2122\\u00AE\\u00A9\\u0000-\\u001F]", " ");
            return Regex.Replace(t, "\\s+", " ").Trim();
        }

        private void BtnCycleCategory_Click(object sender, RoutedEventArgs e)
        {
            _categoryIndex = (_categoryIndex + 1) % Classifier.Categories.Length;
            CategoryLabel.Text = Classifier.Categories[_categoryIndex];
        }

        private void BtnSaveCustom_Click(object sender, RoutedEventArgs e) { TrySaveCustom(); }

        private void TrySaveCustom()
        {
            string title = CleanTitle(CustomNameBox.Text);
            string path = (CustomPathBox.Text ?? "").Trim().Trim('"');
            if (title.Length == 0)
            {
                ShowToast("Enter a game title.", true);
                Keyboard.Focus(CustomNameBox);
                return;
            }
            if (title.Length > 70) title = title.Substring(0, 70).Trim();
            if (path.Length == 0 || !File.Exists(path))
            {
                ShowToast("Choose a game file that exists.", true);
                Keyboard.Focus(CustomPathBox);
                return;
            }
            string norm = Classifier.NormalizeTitle(title);
            foreach (Game existing in _games)
            {
                if (Classifier.NormalizeTitle(existing.Title) == norm)
                {
                    ShowToast("That game is already in your library.", true);
                    return;
                }
            }
            Game game = new Game
            {
                Id = "custom:" + Guid.NewGuid().ToString("N"), Title = title, Platform = "Custom",
                Category = Classifier.Categories[_categoryIndex], InstallDir = Path.GetDirectoryName(path) ?? "",
                LaunchTarget = path, LaunchArgs = "", IsUri = false, Source = "Custom", IconPath = path, SizeBytes = 0
            };
            game.LaunchMode = "default";
            game.LaunchOptions = "";
            _customGames.Add(game);
            SaveCustom();
            _games = Scanner.Deduplicate(_autoGames.Concat(_customGames));
            ApplySettingsToGames();
            HideAddOverlay();
            if (!string.IsNullOrEmpty(SearchBox.Text)) SearchBox.Text = "";
            _filterKey = "all";
            RebuildNav();
            ApplyFilter();
            LibraryScroll.ScrollToTop();
            ShowToast("Added " + title + " to your library.", false);
        }

        // ---- toast ----

        private void ShowToast(string message, bool isError)
        {
            ToastText.Text = message;
            ToastGlyph.Text = isError ? "\uE783" : "\uE73E";
            ToastGlyph.Foreground = (Brush)_window.FindResource(isError ? "DangerText" : "OkText");
            Toast.BorderBrush = (Brush)_window.FindResource(isError ? "ErrorLine" : "LineToast");
            Toast.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Start();
        }
    }

    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            bool scan = args != null && args.Length > 0 && string.Equals(args[0], "--scan", StringComparison.OrdinalIgnoreCase);
            if (scan)
            {
                try
                {
                    List<Game> raw = Scanner.ScanAll(null);
                    List<Game> games = Scanner.Deduplicate(raw);
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "GameDeck scan: {0} games ({1} raw)", games.Count, raw.Count));
                    foreach (Game g in games.OrderBy(x => Classifier.Rank(x.Category)).ThenBy(x => x.Title, StringComparer.OrdinalIgnoreCase))
                    {
                        sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "[{0}] {1} | {2} | {3} | {4} | icon={5}",
                            g.Platform, g.Title, g.Category, g.LaunchTarget, g.InstallDir,
                            string.IsNullOrEmpty(g.IconPath) ? "none" : Path.GetFileName(g.IconPath)));
                    }
                    string output = sb.ToString();
                    if (args.Length > 1 && !args[1].StartsWith("--")) File.WriteAllText(args[1], output, new UTF8Encoding(false));
                    else Console.Write(output);
                    return 0;
                }
                catch (Exception ex)
                {
                    AppLog.Error("scan cli", ex);
                    Console.Error.WriteLine(ex.ToString());
                    return 1;
                }
            }
            try
            {
                Application app = new Application();
                app.ShutdownMode = ShutdownMode.OnMainWindowClose;
                MainWindow main = new MainWindow();
                app.Run(main.Window);
                return 0;
            }
            catch (Exception ex)
            {
                AppLog.Error("startup", ex);
                MessageBox.Show("GameDeck could not start." + Environment.NewLine + Environment.NewLine + ex.Message,
                    "GameDeck", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }
    }

    public static class ThemeManager
    {
        private static readonly Dictionary<string, string[]> Palettes = Create();
        private static readonly Dictionary<string, Color> ColorCache = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Brush> GradientCache = new Dictionary<string, Brush>(StringComparer.OrdinalIgnoreCase);

        private static Dictionary<string, string[]> Create()
        {
            // Order: dark, light
            Dictionary<string, string[]> p = new Dictionary<string, string[]>();
            p["BgRoot"] = new string[] { "#0B0D10", "#F3F5F8" };
            p["BgChrome"] = new string[] { "#0D1014", "#ECEFF4" };
            p["BgCard"] = new string[] { "#13171D", "#FFFFFF" };
            p["BgCardHover"] = new string[] { "#181D25", "#F5F8FC" };
            p["BgElevated"] = new string[] { "#15191F", "#E8ECF2" };
            p["BgHover"] = new string[] { "#1B2027", "#DDE3EC" };
            p["BgPressed"] = new string[] { "#252B34", "#CCD4E0" };
            p["BgSubHover"] = new string[] { "#1D232C", "#E4E9F0" };
            p["BgSelected"] = new string[] { "#1C222B", "#FFFFFF" };
            p["BgInput"] = new string[] { "#0E1115", "#FFFFFF" };
            p["BgInset"] = new string[] { "#12161B", "#FFFFFF" };
            p["BgBadge"] = new string[] { "#1A2029", "#FFFFFF" };
            p["BgDialog"] = new string[] { "#12161B", "#F8F9FB" };
            p["BgOption"] = new string[] { "#0F1318", "#FFFFFF" };
            p["BgAccentSoft"] = new string[] { "#2A1B14", "#FFEDE4" };
            p["BgSegTrack"] = new string[] { "#0E1115", "#E4E8EE" };
            p["BgSegActive"] = new string[] { "#1F2630", "#FFFFFF" };
            p["BgDanger"] = new string[] { "#2A1618", "#FDECEB" };
            p["LineSubtle"] = new string[] { "#1D2128", "#D5DBE4" };
            p["LineNormal"] = new string[] { "#232932", "#DDE2EA" };
            p["LineControl"] = new string[] { "#262C35", "#D2D8E2" };
            p["LineStrong"] = new string[] { "#282E38", "#C7CFDA" };
            p["LineInput"] = new string[] { "#2A313B", "#C9D1DC" };
            p["LineDialog"] = new string[] { "#2B323D", "#C9D1DC" };
            p["LineMenu"] = new string[] { "#2C3440", "#C9D1DC" };
            p["LineBadge"] = new string[] { "#343C48", "#D3D9E3" };
            p["LineFocus"] = new string[] { "#3A4350", "#8E9AAC" };
            p["LineHover"] = new string[] { "#3A424F", "#9AA5B6" };
            p["LineToast"] = new string[] { "#323A46", "#C9D1DC" };
            p["ScrollThumb"] = new string[] { "#343B46", "#B9C2CF" };
            p["Accent"] = new string[] { "#FF6A3D", "#F2551F" };
            p["AccentHover"] = new string[] { "#FF835C", "#FF6A3D" };
            p["AccentPressed"] = new string[] { "#E5562D", "#D94614" };
            p["AccentText"] = new string[] { "#FF8A5B", "#D94614" };
            p["OnAccent"] = new string[] { "#1B0D08", "#FFFFFF" };
            p["AccentFore"] = new string[] { "#FF8A5B", "#C2410C" };
            p["Text1"] = new string[] { "#F5F7FA", "#111827" };
            p["Text2"] = new string[] { "#EEF1F5", "#1F2937" };
            p["Text3"] = new string[] { "#C9D0DA", "#374151" };
            p["Text4"] = new string[] { "#A7B0BE", "#4B5563" };
            p["Text5"] = new string[] { "#8A94A4", "#5B6575" };
            p["Text6"] = new string[] { "#7A8494", "#667080" };
            p["Text7"] = new string[] { "#6F7887", "#6B7584" };
            p["Text8"] = new string[] { "#66707F", "#7A8494" };
            p["CloseHover"] = new string[] { "#E5484D", "#E5484D" };
            p["ClosePressed"] = new string[] { "#B93A3E", "#B93A3E" };
            p["SwitchTrack"] = new string[] { "#3A4350", "#C3CCD9" };
            p["SwitchKnob"] = new string[] { "#F2F4F7", "#1F2733" };
            p["ClosePressed"] = new string[] { "#C93A3F", "#C93A3F" };
            p["OkDot"] = new string[] { "#4ADE80", "#16A34A" };
            p["OkText"] = new string[] { "#4ADE80", "#15803D" };
            p["DangerText"] = new string[] { "#FF7A6B", "#DC2626" };
            p["ScrimStart"] = new string[] { "#D905070A", "#7A0B1220" };
            p["ScrimEnd"] = new string[] { "#9905070A", "#520B1220" };
            p["CoverChipBg"] = new string[] { "#99000000", "#99000000" };
            p["CoverChipText"] = new string[] { "#F2F5F9", "#F2F5F9" };
            p["IcoMoon"] = new string[] { "#FFD98A|#FF8A3D", "#FF8A3D|#E5562D" };
            p["IcoSun"] = new string[] { "#FFC24A", "#FFB020" };
            p["IcoMonitor"] = new string[] { "#5CC8FF", "#2563EB" };
            p["IcoArrow"] = new string[] { "#4ADE80", "#16A34A" };
            p["IcoGear"] = new string[] { "#9AA4B2", "#4B5563" };
            p["IcoGamepad"] = new string[] { "#8E9AB0", "#4B5563" };
            p["IcoInset"] = new string[] { "#0E1115", "#FFFFFF" };
            p["IcoScreen"] = new string[] { "#0B0D10", "#0F172A" };
            return p;
        }

        public static bool IsLight(string theme) { return theme == "light"; }

        public static Color Parse(string hex)
        {
            lock (ColorCache)
            {
                Color c;
                if (ColorCache.TryGetValue(hex, out c)) return c;
                c = (Color)ColorConverter.ConvertFromString(hex);
                ColorCache[hex] = c;
                return c;
            }
        }

        public static string Hex(string key, bool light)
        {
            string[] pair;
            if (!Palettes.TryGetValue(key, out pair)) return "#FF00FF";
            string v = pair[light ? 1 : 0];
            int bar = v.IndexOf('|');
            return bar >= 0 ? (light ? v.Substring(bar + 1) : v.Substring(0, bar)) : v;
        }

        public static Brush GetBrush(string key, bool light)
        {
            string hex = Hex(key, light);
            int bar = hex.IndexOf('|');
            if (bar > 0)
            {
                lock (GradientCache)
                {
                    Brush b;
                    if (GradientCache.TryGetValue(hex, out b)) return b;
                    LinearGradientBrush g = new LinearGradientBrush();
                    g.StartPoint = new Point(0, 0);
                    g.EndPoint = new Point(1, 1);
                    g.GradientStops.Add(new GradientStop(Parse(hex.Substring(0, bar)), 0));
                    g.GradientStops.Add(new GradientStop(Parse(hex.Substring(bar + 1)), 1));
                    g.Freeze();
                    GradientCache[hex] = g;
                    return g;
                }
            }
            SolidColorBrush sb = new SolidColorBrush(Parse(hex));
            sb.Freeze();
            return sb;
        }

        public static void Apply(Window window, string theme)
        {
            bool light = IsLight(theme);
            foreach (KeyValuePair<string, string[]> pair in Palettes)
            {
                window.Resources[pair.Key] = GetBrush(pair.Key, light);
            }
        }
    }

    // Shared geometry helper for the borderless stretch.
    public static class NativeRect
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        public static int Width(RECT r) { return r.Right - r.Left; }
        public static int Height(RECT r) { return r.Bottom - r.Top; }
    }

    public class LaunchPlan
    {
        public ProcessStartInfo Start;
        public bool ConfigEdit;
        public bool Borderless;
        public string LaunchMode = "";
        public string Note = "";
        public string Dropped = "";
    }

    // Works out how to start a game in the selected display mode.
    public static class Launcher
    {
        private static readonly Dictionary<string, Process> Children = new Dictionary<string, Process>();
        private static readonly object Sync = new object();

        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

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

        public static void Remember(string id, Process p)
        {
            if (p == null || string.IsNullOrEmpty(id)) return;
            lock (Sync) { Children[id] = p; }
        }

        public static Process Child(string id)
        {
            Process p;
            lock (Sync) { Children.TryGetValue(id ?? "", out p); }
            return p;
        }

        public static int[] Pids(Process child)
        {
            List<int> list = new List<int>();
            try
            {
                if (child != null)
                {
                    child.Refresh();
                    int pid = child.Id;
                    if (pid > 0) list.Add(pid);
                    try
                    {
                        Process[] all = Process.GetProcesses();
                        foreach (Process q in all)
                        {
                            try { if (q.Id != pid && q.ProcessName.IndexOf(child.ProcessName, StringComparison.OrdinalIgnoreCase) >= 0) list.Add(q.Id); } catch { }
                            finally { q.Dispose(); }
                        }
                    }
                    catch { }
                }
            }
            catch { }
            return list.ToArray();
        }

        private static bool HasFlag(string args, string flag)
        {
            if (string.IsNullOrEmpty(args)) return false;
            string[] parts = args.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string p in parts) if (string.Equals(p, flag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static bool HasBorderlessFlag(string args)
        {
            string[] flags = new string[] { "-popupwindow", "-borderless", "-noborder", "-fullscreenwindowed", "-bordless" };
            foreach (string f in flags) if (HasFlag(args, f)) return true;
            string low = (args ?? "").ToLowerInvariant();
            return low.IndexOf("-fullscreenmode=borderless", StringComparison.Ordinal) >= 0
                || low.IndexOf("-fullscreenmode=borderlessfullscreen", StringComparison.Ordinal) >= 0
                || low.IndexOf("-fullscreenmode=windowedfullscreen", StringComparison.Ordinal) >= 0
                || low.IndexOf("-optionwindowmode=borderless", StringComparison.Ordinal) >= 0
                || low.IndexOf("-optionwindowmode=borderlessfullscreen", StringComparison.Ordinal) >= 0;
        }

        private static bool ContainsText(string text, string value)
        {
            return !string.IsNullOrEmpty(text) && text.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string JoinTokens(List<string> tokens) { return string.Join(" ", tokens.ToArray()); }

        public static string Combine(string a, string b)
        {
            bool ha = !string.IsNullOrEmpty(a) && a.Trim().Length > 0;
            bool hb = !string.IsNullOrEmpty(b) && b.Trim().Length > 0;
            if (ha && hb) return a.Trim() + " " + b.Trim();
            return ha ? a.Trim() : (hb ? b.Trim() : "");
        }

        public static LaunchPlan Build(Game game, string mode, string extra)
        {
            string argText = (extra ?? "").Trim();
            LaunchPlan plan = new LaunchPlan();
            bool isSteam = game != null && game.Id != null && game.Id.StartsWith("steam:", StringComparison.OrdinalIgnoreCase);
            int appId = 0;
            if (isSteam) int.TryParse(game.Id.Substring(6), NumberStyles.Integer, CultureInfo.InvariantCulture, out appId);
            string exe = "";
            if (game != null)
            {
                exe = Scanner.FindGameExe(game.InstallDir, game.Title);
                if (!string.IsNullOrEmpty(exe) && !File.Exists(exe)) exe = "";
                if (exe.Length == 0 && game.IsUri && !string.IsNullOrEmpty(game.InstallDir))
                {
                    // Store link: look for the small launcher file next to the install folder, for example Launch_HLL.exe.
                    try
                    {
                        string[] small = Directory.GetFiles(game.InstallDir, "*Launch*.exe", SearchOption.TopDirectoryOnly);
                        if (small.Length > 0) exe = small[0];
                    }
                    catch { }
                }
            }
            string norm = Classifier.NormalizeTitle(game == null ? "" : game.Title);
            string baseArgs;
            if (isSteam)
            {
                string steam = SteamExePath();
                if (steam.Length == 0)
                {
                    plan.Start = new ProcessStartInfo(game.LaunchTarget ?? "") { UseShellExecute = true };
                    plan.LaunchMode = "steam";
                    plan.Note = "Steam was not found. Started with the Steam link instead.";
                    return plan;
                }
                baseArgs = "-applaunch " + appId.ToString(CultureInfo.InvariantCulture);
                plan.Start = new ProcessStartInfo(steam) { UseShellExecute = false };
            }
            else if (game != null && game.IsUri)
            {
                baseArgs = "";
                plan.Start = new ProcessStartInfo(game.LaunchTarget ?? "") { UseShellExecute = true };
            }
            else
            {
                baseArgs = game == null ? "" : (game.LaunchArgs ?? "");
                plan.Start = new ProcessStartInfo(game == null ? "" : (game.LaunchTarget ?? "")) { UseShellExecute = false };
                if (game != null && !string.IsNullOrEmpty(game.InstallDir) && Directory.Exists(game.InstallDir)) plan.Start.WorkingDirectory = game.InstallDir;
            }
            if (mode == "" || mode == "default")
            {
                plan.Start.Arguments = Combine(baseArgs, argText);
                plan.LaunchMode = "default";
                return plan;
            }
            plan.LaunchMode = mode == "" ? "default" : mode;
            int sw = 1920, sh = 1080;
            try
            {
                sw = GetSystemMetrics(0);
                sh = GetSystemMetrics(1);
            }
            catch { }
            if (sw < 800) sw = 1920;
            if (sh < 600) sh = 1080;
            int ww = Math.Min(1600, Math.Max(960, (int)(sw * 0.8)));
            int wh = Math.Min(960, Math.Max(600, (int)(sh * 0.8)));
            string wwText = ww.ToString(CultureInfo.InvariantCulture);
            string whText = wh.ToString(CultureInfo.InvariantCulture);
            bool isCs2 = appId == 730 || exe.EndsWith("cs2.exe", StringComparison.OrdinalIgnoreCase);
            bool isBf1 = appId == 1238840 || exe.EndsWith("bf1.exe", StringComparison.OrdinalIgnoreCase) || ContainsText(norm, "battlefield1");
            bool isWt = appId == 236390 || ContainsText(norm, "warthunder");
            bool isWows = appId == 552990 || ContainsText(norm, "worldofwarships");
            bool isHll = appId == 686810 || ContainsText(norm, "hellletloose");
            bool isRoblox = exe.EndsWith("RobloxPlayerBeta.exe", StringComparison.OrdinalIgnoreCase) || ContainsText(norm, "roblox");
            bool editable = game != null && !string.IsNullOrEmpty(game.InstallDir) && Directory.Exists(game.InstallDir);
            if (isWt && editable)
            {
                string file = Path.Combine(game.InstallDir, "config.blk");
                if (ConfigFiles.ApplyWarThunder(file, mode))
                {
                    plan.Start.Arguments = baseArgs;
                    plan.Note = "The window mode for War Thunder was set in config.blk (" + mode + ").";
                    return plan;
                }
            }
            if (isWows && editable)
            {
                string file = ConfigFiles.WowsPrefs(game.InstallDir);
                if (file.Length > 0 && ConfigFiles.ApplyWows(file, mode))
                {
                    plan.Start.Arguments = baseArgs;
                    plan.Note = "The window mode for World of Warships was set in " + Path.GetFileName(file) + ".";
                    return plan;
                }
            }
            if (isHll && editable && File.Exists(exe))
            {
                string gu = ConfigFiles.HllGameUserSettings(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
                if (gu.Length > 0 && ConfigFiles.ApplyHll(gu, mode))
                {
                    plan.Start.Arguments = baseArgs;
                    plan.Note = "The window mode for Hell Let Loose was set in GameUserSettings.ini.";
                    return plan;
                }
            }
            if (isBf1 && editable && File.Exists(exe) && (mode == "windowed" || mode == "fullscreen"))
            {
                string prof = ConfigFiles.Bf1Profile(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
                if (prof.Length > 0 && ConfigFiles.ApplyBf1(prof, mode))
                {
                    plan.Start.Arguments = baseArgs;
                    plan.Note = "The window mode for Battlefield 1 was set in PROFSAVE_profile.";
                    return plan;
                }
            }
            List<string> opts = new List<string>();
            string note = "";
            // A store link cannot take extra options. GameDeck starts the game file directly when it knows it and must pass window options.
            bool direct = false;
            if (plan.Start.UseShellExecute && editable && !string.IsNullOrEmpty(exe) && File.Exists(exe) && (isHll || isCs2 || isBf1))
            {
                direct = true;
                plan.Start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = game.InstallDir };
                baseArgs = "";
            }
            if (isRoblox)
            {
                note = "Roblox has no start option for this view. Press F11 in the game to change it.";
                opts.Clear();
                if (argText.Length == 0)
                {
                    return new LaunchPlan
                    {
                        Start = new ProcessStartInfo(game.LaunchTarget ?? "") { UseShellExecute = true },
                        LaunchMode = mode,
                        Note = note
                    };
                }
                opts.Clear();
            }
            else if (mode == "borderless")
            {
                if (!plan.Start.UseShellExecute && isCs2)
                {
                    plan.Borderless = true;
                    opts.Add("-sw");
                    opts.Add("-w " + sw.ToString(CultureInfo.InvariantCulture));
                    opts.Add("-h " + sh.ToString(CultureInfo.InvariantCulture));
                    note = "Starts as a window, then the frame is removed so the window fills the screen.";
                }
                else if (!plan.Start.UseShellExecute && isHll)
                {
                    plan.Borderless = true;
                    opts.Add("-windowed");
                    opts.Add("-ResX=" + sw.ToString(CultureInfo.InvariantCulture));
                    opts.Add("-ResY=" + sh.ToString(CultureInfo.InvariantCulture));
                    note = "Starts as a window, then the frame is removed so the window fills the screen." + (direct ? " GameDeck starts the game file directly. The store app must be signed in. If the game asks for an update, start it normally one time." : "");
                }
                else if (!plan.Start.UseShellExecute && isBf1)
                {
                    plan.Borderless = true;
                    opts.Add("-windowed");
                    note = "Starts as a window, then the frame is removed so the window fills the screen.";
                }
                else
                {
                    plan.Start.Arguments = Combine(baseArgs, argText);
                    plan.Note = "Not available: GameDeck found no borderless switch for this game. Press Alt+Enter in the game (F11 in Roblox), or add a borderless option to the launch options.";
                    return plan;
                }
            }
            else if (mode == "windowed")
            {
                if (isCs2)
                {
                    opts.Add("-sw");
                    opts.Add("-w " + wwText);
                    opts.Add("-h " + whText);
                }
                else if (isHll)
                {
                    opts.Add("-windowed");
                    opts.Add("-ResX=" + wwText);
                    opts.Add("-ResY=" + whText);
                }
                else if (isBf1)
                {
                    opts.Add("-windowed");
                }
                else
                {
                    opts.Add("-windowed");
                    opts.Add("-w " + wwText);
                    opts.Add("-h " + whText);
                }
                note = "Windowed option: " + JoinTokens(opts) + (direct ? " GameDeck starts the game file directly. The store app must be signed in. If the game asks for an update, start it normally one time." : "");
            }
            else if (mode == "fullscreen")
            {
                string already = (baseArgs ?? "") + " " + argText;
                if (!HasFlag(already, "-fullscreen"))
                {
                    opts.Add("-fullscreen");
                    note = "Fullscreen option: -fullscreen";
                }
                else note = "Uses the fullscreen option already in the launch options.";
            }
            if (direct && opts.Count == 0 && argText.Length == 0)
            {
                // No option to pass on this path: keep the store start.
                plan.Start = new ProcessStartInfo(game.LaunchTarget ?? "") { UseShellExecute = true };
                plan.Start.Arguments = "";
                plan.Note = note;
                return plan;
            }
            plan.Start.Arguments = Combine(baseArgs, Combine(JoinTokens(opts), argText));
            plan.Note = note;
            return plan;
        }
        public static void StartWatch(Game game, LaunchPlan plan)
        {
            if (plan == null || plan.Start == null) return;
            if (plan.Start.UseShellExecute)
            {
                Process.Start(plan.Start);
                return;
            }
            if (!File.Exists(plan.Start.FileName))
            {
                ProcessStartInfo fallback = new ProcessStartInfo(game != null ? (game.LaunchTarget ?? "") : plan.Start.FileName) { UseShellExecute = true };
                Process.Start(fallback);
                return;
            }
            Process p = Process.Start(plan.Start);
            if (p == null) return;

        }
    }

    public static class NativeWindow
    {
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out NativeRect.RECT rect);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out NativeRect.RECT rect);
        [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")] private static extern IntPtr SetWindowLongPtr64(IntPtr h, int index, IntPtr value);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")] private static extern int SetWindowLong32(IntPtr h, int index, int value);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);

        private delegate bool EnumProc(IntPtr h, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int cbSize;
            public NativeRect.RECT rcMonitor;
            public NativeRect.RECT rcWork;
            public int dwFlags;
        }

        private const int GwlStyle = -16;
        private const long WsCaption = 0x00C00000L;
        private const long WsThickFrame = 0x00040000L;
        private const long WsBorder = 0x00800000L;
        private const long WsDlgFrame = 0x00400000L;
        private const long WsPopup = 0x80000000L;
        private const long WsClipChildren = 0x02000000L;
        private const long WsMaximizeBox = 0x00010000L;
        private static readonly long FrameStyleBits = WsCaption | WsThickFrame | WsBorder | WsDlgFrame;
        private static readonly uint SwpNoZOrder = 0x0004;
        private static readonly uint SwpNoActivate = 0x0010;
        private static readonly uint SwpFrameChanged = 0x0020;

        [DllImport("user32.dll", EntryPoint = "GetWindowLong")] private static extern int GetWindowLong32(IntPtr h, int index);

        private static long GetStyle(IntPtr h)
        {
            return IntPtr.Size == 8 ? GetWindowLongPtr(h, GwlStyle).ToInt64() : (uint)GetWindowLong32(h, GwlStyle);
        }

        private static void SetStyle(IntPtr h, long style)
        {
            if (IntPtr.Size == 8) SetWindowLongPtr64(h, GwlStyle, new IntPtr(style));
            else SetWindowLong32(h, GwlStyle, unchecked((int)(uint)style));
        }

        private static string WindowText(IntPtr h)
        {
            StringBuilder sb = new StringBuilder(260);
            GetWindowText(h, sb, sb.Capacity);
            return sb.ToString();
        }

        private static string ClassName(IntPtr h)
        {
            StringBuilder sb = new StringBuilder(260);
            GetClassName(h, sb, sb.Capacity);
            return sb.ToString();
        }

        // Window that belongs to the game process. Shell hosts that hold the real window (for example Shipping.exe) are valid.
        public static IntPtr FindWindow(int[] pids, string titleHint, int startedTick)
        {
            IntPtr found = IntPtr.Zero;
            double best = 0;
            string hint = titleHint ?? "";
            int bestRank = int.MaxValue;
            int selfPid = Process.GetCurrentProcess().Id;
            EnumWindows(delegate(IntPtr h, IntPtr lParam)
            {
                try
                {
                    if (!IsWindowVisible(h) || IsIconic(h)) return true;
                    int pid;
                    GetWindowThreadProcessId(h, out pid);
                    if (pid == selfPid) return true;
                    int rank = Array.IndexOf(pids, pid);
                    if (rank < 0) return true;
                    NativeRect.RECT rc;
                    if (!GetWindowRect(h, out rc)) return true;
                    int w = NativeRect.Width(rc), height = NativeRect.Height(rc);
                    if (w < 160 || height < 120) return true;
                    long style = GetStyle(h);
                    // Only windows that still have a full frame.
                    if ((style & FrameStyleBits) != FrameStyleBits) return true;
                    string title = WindowText(h);
                    string cls = ClassName(h);
                    if (cls.Length == 0) return true;
                    if (cls.StartsWith("Shell_", StringComparison.OrdinalIgnoreCase)) return true;
                    if (cls.StartsWith("Windows.UI.", StringComparison.OrdinalIgnoreCase)) return true;
                    if (cls.StartsWith("ApplicationFrame", StringComparison.OrdinalIgnoreCase)) return true;
                    double score = w * (double)height / 100000.0;
                    if (hint.Length > 0 && title.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0) score += 5000;
                    else if (title.Length > 0) score += 250;
                    if (IsZoomed(h)) score += 800;
                    if ((style & WsMaximizeBox) != 0) score += 100;
                    if (cls.StartsWith("Unreal", StringComparison.OrdinalIgnoreCase) || cls.IndexOf("Unity", StringComparison.OrdinalIgnoreCase) >= 0) score += 300;
                    if (cls.IndexOf("Chrome_WidgetWin", StringComparison.OrdinalIgnoreCase) >= 0) score += 60;
                    if (score > best || (score == best && rank < bestRank)) { best = score; bestRank = rank; found = h; }
                }
                catch { }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        // Remove the frame. The window stays a normal top-level window, so the client area keeps its size.
        public static void StripFrame(IntPtr h)
        {
            long s = GetStyle(h);
            s &= ~FrameStyleBits;
            s |= WsPopup;
            SetStyle(h, s);
        }

        // Remove the frame and make the window fill the monitor of the game. The window stays a normal top-level window.
        public static bool MakeBorderless(IntPtr h)
        {
            NativeRect.RECT wr, cr;
            if (!GetWindowRect(h, out wr) || !GetClientRect(h, out cr)) return false;
            long s = GetStyle(h);
            s &= ~FrameStyleBits;
            s |= WsClipChildren;
            SetStyle(h, s);
            IntPtr mon = MonitorFromWindow(h, 2);
            MonitorInfo mi = new MonitorInfo();
            mi.cbSize = Marshal.SizeOf(typeof(MonitorInfo));
            if (mon != IntPtr.Zero && GetMonitorInfo(mon, ref mi))
            {
                int x = mi.rcMonitor.Left, y = mi.rcMonitor.Top;
                int w = mi.rcMonitor.Right - x, height = mi.rcMonitor.Bottom - y;
                if (w >= 160 && height >= 120)
                {
                    SetWindowPos(h, IntPtr.Zero, x, y, w, height, SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
                    return true;
                }
            }
            int cw = NativeRect.Width(cr), ch = NativeRect.Height(cr);
            if (cw < 160 || ch < 120) return false;
            SetWindowPos(h, IntPtr.Zero, wr.Left, wr.Top, cw, ch, SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
            return true;
        }
    }
    // Gives a game that starts with a frame a borderless look when it has no borderless switch.
    public static class FrameStretch
    {
        private static int _lastOutcome;

        // 0 = not tried, 1 = frame removed, 2 = no window found. Read by the test hooks and the details note.
        public static int LastOutcome { get { return _lastOutcome; } }

        public static string Borderless(Process child, string titleHint)
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(120);
            IntPtr h = IntPtr.Zero;
            while (DateTime.UtcNow < deadline)
            {
                try { if (child.HasExited) break; } catch { }
                h = NativeWindow.FindWindow(Launcher.Pids(child), titleHint, 0);
                if (h != IntPtr.Zero) break;
                Thread.Sleep(300);
            }
            if (h == IntPtr.Zero) { _lastOutcome = 2; return "no frame window"; }
            Thread.Sleep(900);
            h = NativeWindow.FindWindow(Launcher.Pids(child), titleHint, 0);
            if (h == IntPtr.Zero) { _lastOutcome = 2; return "no frame window"; }
            NativeWindow.MakeBorderless(h);
            _lastOutcome = 1;
            return "";
        }

        // Puts a game that starts with a frame into a borderless window when it has no borderless switch of its own.
        public static string WindowBehavior(ProcessStartInfo start, string mode, string extra)
        {
            if (mode == "" || mode == "default" || mode == "fullscreen") return "";
            if (start == null || start.UseShellExecute) return "";
            string name = Path.GetFileNameWithoutExtension(start.FileName ?? "").ToLowerInvariant();
            bool isCs2 = name == "cs2";
            bool isBf1 = name == "bf1";
            bool isHll = name.StartsWith("hllep", StringComparison.Ordinal) || name.StartsWith("hllepic", StringComparison.Ordinal);
            string args = (start.Arguments ?? "") + " " + (extra ?? "");
            bool flag = args.IndexOf("-fullscreen", StringComparison.OrdinalIgnoreCase) >= 0
                && args.IndexOf("-fullscreenwindowed", StringComparison.OrdinalIgnoreCase) < 0
                && args.IndexOf("-fullscreenmode", StringComparison.OrdinalIgnoreCase) < 0;
            if (flag || mode == "windowed")
            {
                // Do not strip the frame from a real fullscreen window: a windowed mode keeps its frame. Only -fullscreen is replaced.
                if (mode == "windowed") return "";
                return "Fullscreen option found in the launch options. GameDeck will not remove its frame.";
            }
            if (isHll || isCs2 || isBf1)
            {
                return "";
            }
            return "This game has no borderless switch that GameDeck knows. Press Alt+Enter in the game (F11 in Roblox), or add a borderless option to the launch options.";
        }    }

    // Reads and writes the small display-mode settings that some games keep in their own files.
    public static class ConfigFiles
    {
        private static void WriteText(string path, string text)
        {
            FileAttributes old = File.GetAttributes(path);
            bool readOnly = (old & FileAttributes.ReadOnly) != 0;
            if (readOnly) File.SetAttributes(path, old & ~FileAttributes.ReadOnly);
            try { File.WriteAllText(path, text, new UTF8Encoding(false)); }
            finally { if (readOnly) { try { File.SetAttributes(path, old); } catch { } } }
        }

        private static string Join3(string a, string b, string c)
        {
            return Path.Combine(a, Path.Combine(b, c));
        }

        public static string WowsPrefs(string dir)
        {
            try
            {
                string[] candidates = new string[]
                {
                    Path.Combine(dir, "user_preferences.xml"), Path.Combine(dir, "preferences.xml"),
                    Join3(dir, "profile", "user_preferences.xml"), Join3(dir, "profile", "preferences.xml")
                };
                foreach (string p in candidates) if (File.Exists(p)) return p;
                string profiles = Path.Combine(dir, "profile");
                if (Directory.Exists(profiles))
                {
                    string[] files = Directory.GetFiles(profiles, "*preferences.xml", SearchOption.AllDirectories);
                    if (files.Length > 0) return files[0];
                }
            }
            catch { }
            return "";
        }

        // War Thunder: video block in config.blk.
        public static bool ApplyWarThunder(string file, string mode)
        {
            if (!File.Exists(file)) return false;
            try
            {
                string text = File.ReadAllText(file);
                string modeValue = mode == "borderless" ? "fullscreenwindowed" : mode == "windowed" ? "windowed" : "fullscreen";
                string windowedValue = mode == "fullscreen" ? "no" : "yes";
                Match block = Regex.Match(text, @"video\s*\{([^}]*)\}", RegexOptions.Singleline);
                if (!block.Success) return false;
                string inner = block.Groups[1].Value;
                string updated = Regex.Replace(inner, @"(\bmode\s*:\s*t\s*=\s*"")[^""]*("")", "${1}" + modeValue + "${2}");
                updated = Regex.Replace(updated, @"(\bwindowed\s*:\s*b\s*=\s*)(yes|no)", "${1}" + windowedValue);
                string newText = text.Substring(0, block.Index) + "video{" + updated + "}" + text.Substring(block.Index + block.Length);
                if (newText == text) return false;
                WriteText(file, newText);
                return true;
            }
            catch (Exception ex) { AppLog.Error("war thunder config", ex); return false; }
        }

        // World of Warships: windowMode on the device tag.
        public static bool ApplyWows(string file, string mode)
        {
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) return false;
            try
            {
                string text = File.ReadAllText(file);
                Match m = Regex.Match(text, "<device\\b[^>]*>");
                if (!m.Success) return false;
                string tag = m.Value;
                string value = mode == "borderless" ? "BORDERLESS_FULLSCREEN" : mode == "windowed" ? "WINDOWED" : "EXCLUSIVE_FULLSCREEN";
                string newTag = Regex.Replace(tag, "(windowMode=\")([^\"]*)(\")", "${1}" + value + "${3}");
                if (newTag == tag) return false;
                string newText = text.Substring(0, m.Index) + newTag + text.Substring(m.Index + m.Length);
                WriteText(file, newText);
                return true;
            }
            catch (Exception ex) { AppLog.Error("wows config", ex); return false; }
        }

        public static string HllGameUserSettings(string localApp)
        {
            try
            {
                string dir = Join3(localApp, Path.Combine("HLL", "Saved"), Path.Combine("Config", "WindowsClient"));
                string p = Path.Combine(dir, "GameUserSettings.ini");
                if (File.Exists(p)) return p;
                string p2 = Path.Combine(dir, "HLLGameUserSettings.ini");
                if (File.Exists(p2)) return p2;
            }
            catch { }
            return "";
        }

        // Hell Let Loose: FullscreenMode in GameUserSettings.ini (0 fullscreen, 1 borderless, 2 windowed).
        public static bool ApplyHll(string file, string mode)
        {
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) return false;
            try
            {
                string text = File.ReadAllText(file);
                string value = mode == "borderless" ? "1" : mode == "windowed" ? "2" : "0";
                if (!Regex.IsMatch(text, "FullscreenMode=\\d+")) return false;
                string newText = Regex.Replace(text, "FullscreenMode=\\d+", "FullscreenMode=" + value);
                if (newText == text) return false;
                WriteText(file, newText);
                return true;
            }
            catch (Exception ex) { AppLog.Error("hll config", ex); return false; }
        }

        public static string Bf1Profile(string docs)
        {
            try
            {
                string p = Join3(docs, "Battlefield 1", Path.Combine("settings", "PROFSAVE_profile"));
                return File.Exists(p) ? p : "";
            }
            catch { return ""; }
        }

        // Battlefield 1: GstRender.FullscreenEnabled and GstRender.FullscreenMode in PROFSAVE_profile.
        public static bool ApplyBf1(string file, string mode)
        {
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) return false;
            try
            {
                string text = File.ReadAllText(file);
                if (!Regex.IsMatch(text, "GstRender\\.FullscreenEnabled")) return false;
                string enabled = mode == "windowed" ? "0" : "1";
                string fsMode = mode == "windowed" ? "0" : "1";
                string newText = Regex.Replace(text, "(GstRender\\.FullscreenEnabled\\s+)\\d+", "${1}" + enabled);
                newText = Regex.Replace(newText, "(GstRender\\.FullscreenMode\\s+)\\d+", "${1}" + fsMode);
                if (newText == text) return false;
                WriteText(file, newText);
                return true;
            }
            catch (Exception ex) { AppLog.Error("bf1 config", ex); return false; }
        }
    }


    public static class Tray
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint message, ref NotifyIconData data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr RegisterClassEx(ref WindowClass cls);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowEx(int exStyle, string className, string title, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
        [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr h, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);

        private delegate IntPtr WndProc(IntPtr h, uint msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NotifyIconData
        {
            public int cbSize;
            public IntPtr hWnd;
            public uint uID;
            public uint uFlags;
            public uint uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
            public uint dwState;
            public uint dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
            public uint uTimeoutOrVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
            public uint dwInfoFlags;
            public Guid guidItem;
            public IntPtr hBalloonIcon;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WindowClass
        {
            public uint cbSize;
            public uint style;
            public WndProc lpfnWndProc;
            public int cbClsExtra;
            public int cbWndExtra;
            public IntPtr hInstance;
            public IntPtr hIcon;
            public IntPtr hCursor;
            public IntPtr hbrBackground;
            public string lpszMenuName;
            public string lpszClassName;
            public IntPtr hIconSm;
        }

        private const uint WmUser = 0x0400;
        private const uint WmTray = WmUser + 101;
        private const uint WmLButtonUp = 0x0202;
        private const uint WmRButtonUp = 0x0205;
        private const uint WmLButtonDblClk = 0x0203;
        private const uint NimAdd = 0;
        private const uint NimDelete = 2;
        private const uint NifMessage = 0x1;
        private const uint NifIcon = 0x2;
        private const uint NifTip = 0x4;
        private static readonly object Sync = new object();
        private static IntPtr _hwnd;
        private static IntPtr _hIcon;
        private static WndProc _proc;
        private static Action _onOpen;

        public static void Show(Action onOpen)
        {
            lock (Sync)
            {
                _onOpen = onOpen;
                try
                {
                    if (_hwnd == IntPtr.Zero)
                    {
                        string cls = "GameDeckTray" + Guid.NewGuid().ToString("N").Substring(0, 8);
                        _proc = delegate(IntPtr h, uint msg, IntPtr wParam, IntPtr lParam)
                        {
                            if (msg == WmTray)
                            {
                                int ev = (int)(lParam.ToInt64() & 0xFFFF);
                                if (ev == WmLButtonUp || ev == WmLButtonDblClk || ev == WmRButtonUp)
                                {
                                    Action a = _onOpen;
                                    if (a != null) a();
                                    return IntPtr.Zero;
                                }
                            }
                            return DefWindowProc(h, msg, wParam, lParam);
                        };
                        IntPtr instance = GetModuleHandle(null);
                        WindowClass wc = new WindowClass();
                        wc.cbSize = (uint)Marshal.SizeOf(typeof(WindowClass));
                        wc.lpfnWndProc = _proc;
                        wc.hInstance = instance;
                        wc.lpszClassName = cls;
                        RegisterClassEx(ref wc);
                        _hwnd = CreateWindowEx(0, cls, "GameDeckTray", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
                    }
                    if (_hwnd == IntPtr.Zero) return;
                    try
                    {
                        if (_hIcon == IntPtr.Zero)
                        {
                            Drawing.Icon icon = Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
                            if (icon != null)
                            {
                                _hIcon = icon.Handle;
                                icon.Dispose();
                            }
                        }
                    }
                    catch { }
                    NotifyIconData data = MakeData();
                    Shell_NotifyIcon(NimAdd, ref data);
                }
                catch { }
            }
        }

        private static NotifyIconData MakeData()
        {
            NotifyIconData data = new NotifyIconData();
            data.cbSize = Marshal.SizeOf(typeof(NotifyIconData));
            data.hWnd = _hwnd;
            data.uID = 1;
            data.uFlags = NifIcon | NifTip | NifMessage;
            data.uCallbackMessage = WmTray;
            data.hIcon = _hIcon != IntPtr.Zero ? _hIcon : IntPtr.Zero;
            data.szTip = "GameDeck is running. Click to open the library.";
            return data;
        }

        public static void Hide()
        {
            lock (Sync)
            {
                if (_hwnd == IntPtr.Zero) return;
                try
                {
                    NotifyIconData data = MakeData();
                    Shell_NotifyIcon(NimDelete, ref data);
                }
                catch { }
            }
        }
    }

}
