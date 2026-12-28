using System;
using System.IO;

namespace EasyModLoader
{
    /// <summary>
    /// A mod that crashes or freezes the game while it is checked or started would do so every time, and nobody could reach
    /// the menu to switch it off. So its name is written down before and wiped afterwards. If the name is still there at the
    /// next start, that mod stays off.
    /// </summary>
    internal static class CrashGuard
    {
        public const string Checking = "checking", Starting = "starting"; // these may happen at the same time
        private const string Hostile = "hostile";

        public static string StoppedKey, StoppedName; // the mod that ended the last session, until the player has been told
        public static bool WasHostile;                // it did not crash, the loader has closed the game because of it

        private static string Note(string phase) => Path.Combine(Paths.Home, phase + "-mod.txt");

        public static void Check()
        {
            foreach (string phase in new[] { Checking, Starting, Hostile })
            {
                try
                {
                    if (!File.Exists(Note(phase))) continue;
                    string[] lines = File.ReadAllLines(Note(phase));
                    File.Delete(Note(phase));
                    if (lines.Length < 2 || !Settings.IsEnabled(lines[0])) continue;
                    Settings.SetEnabled(lines[0], false);
                    StoppedKey = lines[0];
                    StoppedName = lines[1];
                    WasHostile = phase == Hostile;
                    Log.Warn("'" + StoppedName + "' has ended the last session (" + phase + "), so it has been switched off");
                }
                catch (Exception e) { Log.Warn("crash guard: " + e.Message); }
            }
        }

        public static void Run(CSharpMod mod, string phase, Action action)
        {
            Write(mod, phase);
            try { action(); }
            finally
            {
                try { File.Delete(Note(phase)); }
                catch (Exception e) { Log.Warn("crash guard: " + e.Message); }
            }
        }

        /// <summary>For the message at the next start.</summary>
        public static void Accuse(CSharpMod mod)
        {
            if (mod != null) Write(mod, Hostile);
        }

        private static void Write(CSharpMod mod, string phase)
        {
            try { File.WriteAllLines(Note(phase), new[] { mod.Key, Permissions.OneLine(mod.Meta.Name) }); }
            catch (Exception e) { Log.Warn("crash guard: " + e.Message); }
        }
    }
}
