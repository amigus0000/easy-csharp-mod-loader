using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace EasyModLoader
{
    internal sealed class Settings
    {
        /// <summary>Show C# mods from Workshop subscriptions. Showing runs nothing: every mod is off until it is enabled, and checked then.</summary>
        public bool WorkshopMods = true;

        /// <summary>Get new versions of the loader by itself.</summary>
        public bool AutoUpdate = true;

        /// <summary>Mods that are switched on: folders in Mods/, or "workshop/number".</summary>
        public HashSet<string> Enabled = new HashSet<string>();

        /// <summary>
        /// What the player has decided about a mod that wanted more than usual: nothing (it runs without), single permissions,
        /// or "everything". Belongs to exactly this code: when the mod changes, the question comes again.
        /// </summary>
        public Dictionary<string, string[]> Allowed = new Dictionary<string, string[]>();

        /// <summary>Where mods that were added by a link came from.</summary>
        public Dictionary<string, string> Links = new Dictionary<string, string>();

        /// <summary>What the player has deleted from Mods/ while the game was using it. The next start takes it away.</summary>
        public HashSet<string> DeleteNext = new HashSet<string>();

        public const string Everything = "everything";

        [JsonIgnore] public static Settings Current { get; private set; } = new Settings();
        private static readonly object Gate = new object();

        public static bool IsEnabled(string key) { lock (Gate) return Current.Enabled.Contains(key); }
        public static string[] AllowedFor(string hash) { lock (Gate) return Current.Allowed.TryGetValue(hash, out string[] kinds) ? kinds : null; }

        public static void SetEnabled(string key, bool on) => Change(s => { if (on) s.Enabled.Add(key); else s.Enabled.Remove(key); });
        public static void Allow(string hash, IEnumerable<string> kinds) => Change(s => s.Allowed[hash] = kinds.Distinct().ToArray());

        public static void Change(Action<Settings> change)
        {
            lock (Gate)
            {
                change(Current);
                Save();
            }
        }

        public static void Load()
        {
            if (!File.Exists(Paths.Settings)) return;
            try
            {
                Settings read = JsonConvert.DeserializeObject<Settings>(File.ReadAllText(Paths.Settings)) ?? new Settings();
                read.Enabled = read.Enabled ?? new HashSet<string>();
                read.Allowed = read.Allowed ?? new Dictionary<string, string[]>();
                read.Links = read.Links ?? new Dictionary<string, string>();
                read.DeleteNext = read.DeleteNext ?? new HashSet<string>();
                Current = read;
            }
            catch (Exception e)
            {
                // Everything stays off, and the broken file is kept for the player to look at.
                Log.Error("settings.json is damaged, starting with defaults: " + e.Message);
                File.Copy(Paths.Settings, Paths.Settings + ".broken", true);
            }
        }

        private static void Save()
        {
            try
            {
                Directory.CreateDirectory(Paths.Home);
                string temporary = Paths.Settings + ".tmp";
                File.WriteAllText(temporary, JsonConvert.SerializeObject(Current, Formatting.Indented));
                if (File.Exists(Paths.Settings)) File.Delete(Paths.Settings);
                File.Move(temporary, Paths.Settings);
            }
            catch (Exception e) { Log.Error("could not save the settings: " + e.Message); }
        }
    }
}
