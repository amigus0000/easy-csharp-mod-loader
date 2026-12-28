using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security;

namespace EasyModLoader
{
    /// <summary>
    /// The limits of one mod while it runs. The code of every mod is rewritten before it starts, so that each call that could
    /// do harm comes past here first, whether the mod makes it openly, through a delegate or by reflection.
    /// </summary>
    public sealed class Sandbox
    {
        private static readonly ConcurrentDictionary<string, Sandbox> All = new ConcurrentDictionary<string, Sandbox>();
        private static readonly ConcurrentDictionary<Assembly, Sandbox> Owners = new ConcurrentDictionary<Assembly, Sandbox>();
        private static readonly StringComparison Case = Platform.Windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        // A mod has no business writing programs, scripts or more code, not even into its own folder.
        private static readonly HashSet<string> Programs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".exe", ".dll", ".com", ".scr", ".pif", ".cpl", ".msi", ".msp", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta",
            ".lnk", ".url", ".reg", ".inf", ".jar", ".sh", ".bash", ".run", ".desktop", ".service", ".so", ".py", ".pl", ".rb", ".appimage", ".cs", ".text"
        };

        public readonly string Key, Name, Folder, Private;
        private volatile HashSet<string> allowed;
        private readonly ConcurrentDictionary<string, bool> picked = new ConcurrentDictionary<string, bool>(); // files the player chose for this mod
        private readonly ConcurrentDictionary<string, int> stopped = new ConcurrentDictionary<string, int>();

        /// <summary>Raised on whatever thread the mod was using: sandbox, kind, what it tried.</summary>
        public static event Action<Sandbox, string, string> Stopped;

        private Sandbox(string key, string name, string folder)
        {
            Key = key;
            Name = name;
            Folder = Path.GetFullPath(folder);
            Private = Path.Combine(Paths.Data, Safe(key));
        }

        /// <summary>The sandbox of a mod. It stays the same while the game runs, since the code of the mod holds on to it; only what is allowed can change.</summary>
        internal static Sandbox For(string key, string name, string folder, IEnumerable<string> allowed)
        {
            Sandbox box = All.GetOrAdd(key, k => new Sandbox(k, name, folder));
            box.allowed = new HashSet<string>(allowed);
            return box;
        }

        /// <summary>Called by the rewritten code of a mod, once per assembly.</summary>
        public static Sandbox Of(string key) => All.TryGetValue(key, out Sandbox box) ? box : throw new SecurityException("no sandbox for " + key);

        // ---- which code belongs to which mod ----

        public static void Own(Assembly assembly, Sandbox box) => Owners[assembly] = box;
        public static bool IsMod(Assembly assembly) => Owners.ContainsKey(assembly);
        public Assembly[] Assemblies => Owners.Where(o => o.Value == this).Select(o => o.Key).ToArray();
        public static Sandbox OwnerOf(Assembly assembly) => assembly != null && Owners.TryGetValue(assembly, out Sandbox box) ? box : null;

        // ---- permissions ----

        public bool Allows(string kind) => allowed.Contains(kind);

        /// <summary>Goes on if the player has allowed this, and ends the mod's call with an exception otherwise.</summary>
        public void Demand(string kind, string what)
        {
            if (!allowed.Contains(kind)) throw Refuse(kind, what);
        }

        /// <summary>Remembers what was stopped and tells the player, once.</summary>
        public void Note(string kind, string what)
        {
            if (stopped.Count < 1000 && stopped.AddOrUpdate(kind + "|" + what, 1, (_, n) => n + 1) == 1) Stopped?.Invoke(this, kind, what);
        }

        public Exception Refuse(string kind, string what)
        {
            Note(kind, what);
            string text = "Easy C# Mod Loader does not let \"" + Name + "\" do this: " + what;
            switch (kind)
            {
                case "files": return new UnauthorizedAccessException(text);
                case "internet": return new System.Net.WebException(text);
                default: return new SecurityException(text);
            }
        }

        /// <summary>What was refused since the game started: "kind|what".</summary>
        public string[] Refused => stopped.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();

        // ---- files ----

        public string PrivateFolder(string name)
        {
            string folder = name == null ? Private : Path.Combine(Private, name);
            Directory.CreateDirectory(folder);
            return folder;
        }

        public void Pick(IEnumerable<string> files)
        {
            foreach (string file in files) picked[Path.GetFullPath(file)] = true;
        }

        /// <summary>The path a mod may use for what it wants to do. Also finds files whose path was written for Windows.</summary>
        public string Reach(string path, bool write, string what)
        {
            if (string.IsNullOrEmpty(path)) return path; // the function itself complains about that
            string found = Repair(path), full = Path.GetFullPath(found);
            // With ".." in it, the system could follow a link first and end up elsewhere than the path that was looked at.
            if (write ? MayWrite(full) : MayRead(full)) return found.Contains("..") ? full : found;
            if (write && IsProgram(full) && Inside(full, Folder, Private)) throw Refuse("files", "write a program: " + Path.GetFileName(full));
            throw Refuse("files", what + " " + full);
        }

        public bool MayRead(string full)
        {
            if (full.IndexOf('\0') >= 0) return false;
            if (picked.ContainsKey(full)) return true;
            if (Inside(full, Folder, Private)) return !Linked(full);
            return Inside(full, Paths.Game, Paths.Workshop) && !Inside(full, Paths.Home) && !Linked(full);
        }

        public bool MayWrite(string full) =>
            full.IndexOf('\0') < 0 && Inside(full, Folder, Private) && !IsProgram(full) && !HasStream(full) && !Linked(full);

        // Windows drops spaces and dots at the end of a name, so "virus.exe. " would become a program too.
        private static bool IsProgram(string full) => Programs.Contains(Path.GetExtension(full.TrimEnd(' ', '.')));

        internal static bool Inside(string full, params string[] roots) => roots.Any(root =>
            root != null && (full.Length == root.Length || full.Length > root.Length && (full[root.Length] == '/' || full[root.Length] == '\\')) && full.StartsWith(root, Case));

        // "file.txt:hidden.exe" on Windows
        private static bool HasStream(string full) => Platform.Windows && full.IndexOf(':', Math.Min(2, full.Length)) >= 0;

        /// <summary>A link inside the allowed folders may lead out of them.</summary>
        private static bool Linked(string full)
        {
            string root = new[] { Paths.Game, Paths.Workshop }.Where(r => Inside(full, r)).OrderByDescending(r => r.Length).FirstOrDefault();
            for (string at = full; at != null && (root == null ? at.Length > 3 : at.Length > root.Length + 1); at = Path.GetDirectoryName(at))
            {
                try
                {
                    if ((File.GetAttributes(at) & FileAttributes.ReparsePoint) != 0 && !Roots(at)) return true;
                }
                catch (IOException) { } // does not exist yet
                catch (UnauthorizedAccessException) { return true; }
            }
            return false;
        }

        // Some players keep the whole folder of a mod elsewhere and link to it. That link was not made by the mod.
        private static bool Roots(string at) => All.Values.Any(b => string.Equals(b.Folder, at, Case));

        /// <summary>Mods are written on Windows, where "Sprites\Gun.PNG" finds sprites/gun.png. On Linux it does not.</summary>
        public string Repair(string path)
        {
            if (Platform.Windows) return path;
            string unix = path.Replace('\\', '/');
            if (File.Exists(unix) || Directory.Exists(unix)) return unix;
            string full = Path.GetFullPath(unix);
            foreach (string root in new[] { Folder, Private, Paths.Game })
                if (Inside(full, root)) return ModPaths.Find(root, full.Substring(root.Length).TrimStart('/')) ?? unix;
            return unix;
        }

        /// <summary>A name for a folder of its own, whatever characters the name of the mod has.</summary>
        public static string Safe(string key) => new string(key.Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.' ? c : '_').ToArray()).Trim('.', ' ');
    }
}
