using System;
using System.IO;

namespace EasyModLoader
{
    /// <summary>
    /// The two lists in the game's data folder that tell Unity what to load at the start. The loader adds one entry to each;
    /// nothing else of the game is touched. An update of the game may bring new lists, then the entries are put back.
    /// Also part of the Windows installer. Uses only the most basic library, because it runs before anything else is loaded.
    /// </summary>
    internal static class GameFiles
    {
        public const string Dll = "EasyModLoader.Boot.dll", Home = "EasyModLoader", DataFolder = "People Playground_Data";
        private const string Entry = "{\"assemblyName\":\"EasyModLoader.Boot\",\"nameSpace\":\"EasyModLoader\",\"className\":\"Boot\",\"methodName\":\"Init\",\"loadTypes\":1,\"isUnityClass\":false}";
        private const string Middle = "],\"types\":[";

        private static string Assemblies(string game) => Path.Combine(game, DataFolder, "ScriptingAssemblies.json");
        private static string Starts(string game) => Path.Combine(game, DataFolder, "RuntimeInitializeOnLoads.json");
        private static string Managed(string game) => Path.Combine(game, DataFolder, "Managed", Dll);

        public static bool IsGame(string folder) => File.Exists(Assemblies(folder)) && File.Exists(Starts(folder)) && Directory.Exists(Path.Combine(folder, DataFolder, "Managed"));

        public static bool IsInPlace(string game) => File.Exists(Managed(game)) && Same(Path.Combine(game, Home, Dll), Managed(game))
            && File.ReadAllText(Assemblies(game)).Contains("\"" + Dll + "\"") && File.ReadAllText(Starts(game)).Contains(Entry);

        /// <summary>Puts everything in place that is missing. True if something had to be done.</summary>
        public static bool Repair(string game)
        {
            if (IsInPlace(game)) return false;
            string assemblies = File.ReadAllText(Assemblies(game)), starts = File.ReadAllText(Starts(game));
            if (!assemblies.Contains("\"" + Dll + "\""))
            {
                int middle = assemblies.IndexOf(Middle, StringComparison.Ordinal), end = assemblies.LastIndexOf("]}", StringComparison.Ordinal);
                if (!assemblies.StartsWith("{\"names\":[\"") || middle < 0 || end < middle || Count(assemblies, 0, middle) != Count(assemblies, middle + Middle.Length, end))
                    throw new InvalidDataException("ScriptingAssemblies.json looks different than expected");
                assemblies = assemblies.Substring(0, middle) + ",\"" + Dll + "\"" + assemblies.Substring(middle, end - middle) + ",16" + assemblies.Substring(end);
            }
            if (!starts.Contains(Entry))
            {
                int end = starts.LastIndexOf("]}", StringComparison.Ordinal);
                if (!starts.StartsWith("{\"root\":[") || end < 0) throw new InvalidDataException("RuntimeInitializeOnLoads.json looks different than expected");
                starts = starts.Substring(0, end) + (starts[end - 1] == '[' ? "" : ",") + Entry + starts.Substring(end);
            }
            File.Copy(Path.Combine(game, Home, Dll), Managed(game), true);
            Replace(Assemblies(game), assemblies);
            Replace(Starts(game), starts);
            return true;
        }

        /// <summary>Takes the entries out again; the lists are then byte for byte what they were.</summary>
        public static void Remove(string game)
        {
            string assemblies = File.ReadAllText(Assemblies(game)), starts = File.ReadAllText(Starts(game)), name = "\"" + Dll + "\"";
            int at = assemblies.IndexOf(name, StringComparison.Ordinal), middle = assemblies.IndexOf(Middle, StringComparison.Ordinal);
            if (at >= 0 && middle > at)
            {
                int number = Count(assemblies, 0, at) - 1, from = middle + Middle.Length;
                for (int i = 0; i < number; i++) from = assemblies.IndexOf(',', from) + 1;
                int to = assemblies.IndexOfAny(new[] { ',', ']' }, from);
                assemblies = Without(assemblies, from, to);
                assemblies = Without(assemblies, at, at + name.Length);
                Replace(Assemblies(game), assemblies);
            }
            at = starts.IndexOf(Entry, StringComparison.Ordinal);
            if (at >= 0) Replace(Starts(game), Without(starts, at, at + Entry.Length));
            if (File.Exists(Managed(game))) File.Delete(Managed(game));
        }

        // Cuts something out of a list together with one of the commas around it.
        private static string Without(string text, int from, int to)
        {
            if (text[from - 1] == ',') from--;
            else if (text[to] == ',') to++;
            return text.Substring(0, from) + text.Substring(to);
        }

        private static int Count(string text, int from, int to)
        {
            int count = 1;
            for (int i = from; i < to; i++) if (text[i] == ',') count++;
            return count;
        }

        /// <summary>In one step, so that the game never finds half a file.</summary>
        private static void Replace(string file, string text)
        {
            if (File.ReadAllText(file) == text) return;
            string next = file + ".new";
            File.WriteAllText(next, text, new System.Text.UTF8Encoding(false));
            File.Delete(file);
            File.Move(next, file);
        }

        private static bool Same(string one, string other)
        {
            if (!File.Exists(one)) return true; // nothing to compare with
            byte[] a = File.ReadAllBytes(one), b = File.ReadAllBytes(other);
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }
}
