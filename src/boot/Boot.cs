using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace EasyModLoader
{
    /// <summary>
    /// The only part of the loader that lies among the game's own files. Starts the newest version of the loader that is
    /// there, and goes back to the one before if the newest does not reach the main menu twice in a row.
    /// </summary>
    public static class Boot
    {
        private static string home, chosen;
        private static string Note => Path.Combine(home, "starting.txt");
        private static string Bad => Path.Combine(home, "bad.txt");

        /// <summary>Called by Unity at startup; the entry in RuntimeInitializeOnLoads.json asks for it.</summary>
        public static void Init()
        {
            home = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Application.dataPath)), GameFiles.Home);
            try
            {
                List<Version> versions = Versions();
                var bad = new List<string>(File.Exists(Bad) ? File.ReadAllLines(Bad) : new string[0]);
                string[] note = File.Exists(Note) ? File.ReadAllLines(Note) : new string[0];
                int tries = note.Length > 1 && int.TryParse(note[1], out int before) ? before : 0;
                if (tries >= 2 && versions.Count > 1)
                {
                    Debug.LogError("[EasyModLoader] version " + note[0] + " did not start twice, going back to an older one");
                    bad.Add(note[0]);
                    File.WriteAllLines(Bad, bad.ToArray());
                }
                versions.RemoveAll(v => bad.Contains(v.ToString()) && versions.Count > 1);
                foreach (Version version in versions)
                {
                    chosen = version.ToString();
                    File.WriteAllLines(Note, new[] { chosen, (note.Length > 0 && note[0] == chosen ? tries + 1 : 1).ToString() });
                    string folder = Path.Combine(home, chosen);
                    try
                    {
                        // From memory and not from the file, so that Windows does not lock it.
                        Assembly loader = Assembly.Load(File.ReadAllBytes(Path.Combine(folder, "EasyModLoader.dll")));
                        loader.GetType("EasyModLoader.Loader", true).GetMethod("Start").Invoke(null, new object[] { folder, (Action)Confirm });
                        return;
                    }
                    catch (Exception e)
                    {
                        Debug.LogError("[EasyModLoader] version " + chosen + " could not start: " + (e is TargetInvocationException ? e.InnerException : e));
                    }
                }
            }
            catch (Exception e) { Debug.LogError("[EasyModLoader] could not start: " + e); }
        }

        /// <summary>Newest first. "complete" is written last, so a folder without it was not finished.</summary>
        private static List<Version> Versions()
        {
            var versions = new List<Version>();
            foreach (string folder in Directory.GetDirectories(home))
                if (Version.TryParse(Path.GetFileName(folder), out Version version) && File.Exists(Path.Combine(folder, "complete"))) versions.Add(version);
            versions.Sort((a, b) => b.CompareTo(a));
            return versions;
        }

        /// <summary>The loader calls this once the main menu has been there for a moment.</summary>
        private static void Confirm()
        {
            try
            {
                File.Delete(Note);
                foreach (Version old in Versions())
                    if (old < new Version(chosen)) Directory.Delete(Path.Combine(home, old.ToString()), true);
            }
            catch (Exception e) { Debug.LogWarning("[EasyModLoader] " + e.Message); }
        }
    }
}

namespace Doorstop
{
    /// <summary>
    /// Windows only: winhttp.dll from the Unity Doorstop project calls this before Unity reads its lists. So an update of the
    /// game that has replaced them does no harm: the entries are back in the very same start.
    /// </summary>
    public static class Entrypoint
    {
        public static void Start()
        {
            string game = Path.GetDirectoryName(Environment.GetEnvironmentVariable("DOORSTOP_PROCESS_PATH")), log = Path.Combine(game, EasyModLoader.GameFiles.Home, "repair.log");
            try
            {
                if (EasyModLoader.GameFiles.Repair(game)) File.WriteAllText(log, DateTime.Now + " put the loader back in place\r\n");
            }
            catch (Exception e)
            {
                try { File.WriteAllText(log, DateTime.Now + " " + e + "\r\n"); }
                catch (Exception) { } // the game has to start in any case
            }
        }
    }
}
