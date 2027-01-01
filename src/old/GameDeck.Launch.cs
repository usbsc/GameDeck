using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Xml;
using Microsoft.Win32;

namespace GameDeck
{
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
    }

    // Short line shown on the cover in the details panel. Games without an entry get a generic line.
    // [GT:tail]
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
}
