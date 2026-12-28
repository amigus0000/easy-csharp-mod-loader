using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace EasyModLoader
{
    /// <summary>Something the check found in the code of a mod.</summary>
    public sealed class Finding
    {
        public string Kind;   // see Permissions.cs
        public string What;   // the function, address or file
        public bool Virus;    // no mod needs this: the mod does not start at all

        public Finding() { }
        public Finding(string kind, string what, bool virus = false) { Kind = kind; What = what; Virus = virus; }
        public override string ToString() => (Virus ? "!" : "") + Kind + "|" + What;
        public static Finding Parse(string line)
        {
            bool virus = line.StartsWith("!");
            string[] parts = line.Substring(virus ? 1 : 0).Split(new[] { '|' }, 2);
            return new Finding(parts[0], parts.Length > 1 ? parts[1] : "", virus);
        }
    }

    public sealed class CheckJob
    {
        public string Name, Key, Folder;
        public string[] Sources = new string[0];      // to compile
        public byte[] Library;                         // or a finished library
        public string[] References = new string[0];   // of the game, full paths
        public string[] Libraries = new string[0];    // the mod's own .dll files, full paths
    }

    public sealed class CheckResult
    {
        public string[] Errors = new string[0];
        public List<Finding> Findings = new List<Finding>();
        public byte[] Safe;       // rewritten, for the sandbox
        public byte[] Original;   // as compiled, for a mod the player has given full access
        public string Id;         // of the rewritten assembly
    }

    /// <summary>Implemented by EasyModLoader.Check.dll, which brings the C# compiler along and is only loaded when there is something to check.</summary>
    public interface IChecker
    {
        CheckResult Check(CheckJob job);
    }

    /// <summary>Everything a mod wants to run goes through here, also what it loads later on.</summary>
    public static class Loading
    {
        /// <summary>The name of the class that the check adds to every assembly.</summary>
        public const string Helper = "<EasyModLoader>";

        private static readonly ConcurrentDictionary<Guid, Sandbox> Approved = new ConcurrentDictionary<Guid, Sandbox>();
        private static readonly object Gate = new object();
        private static IChecker checker;
        public static string[] References = new string[0];

        public static IChecker Checker
        {
            get { lock (Gate) return checker ?? (checker = (IChecker)Activator.CreateInstance(Assembly.LoadFrom(Path.Combine(Paths.Version, "EasyModLoader.Check.dll")).GetType("EasyModLoader.Check.Checker", true))); }
            set { checker = value; }
        }

        /// <summary>Set once a mod with full access runs; that may load what it likes.</summary>
        public static bool Trusting;

        /// <summary>Gets the file of a library that has been loaded although nobody has checked it. None of its code has run yet.</summary>
        public static Action<string> Unchecked;

        // Where the libraries of the game lie, also in the words of the runtime: with links in the path the two may differ.
        private static readonly string[] Homes = new[] { typeof(ModAPI), typeof(UnityEngine.Object), typeof(object) }.Select(t => Path.GetDirectoryName(Path.GetFullPath(t.Assembly.Location)))
            .Concat(new[] { Paths.Managed, Paths.Version }).Distinct().ToArray();

        static Loading()
        {
            AppDomain.CurrentDomain.AssemblyLoad += (_, e) =>
            {
                Assembly loaded = e.LoadedAssembly;
                if (loaded is System.Reflection.Emit.AssemblyBuilder) return;
                if (Approved.TryGetValue(loaded.ManifestModule.ModuleVersionId, out Sandbox box)) { Sandbox.Own(loaded, box); return; }
                if (Trusting || string.IsNullOrEmpty(loaded.Location) || IsOfGame(loaded)) return;
                string file = Path.GetFullPath(loaded.Location);
                if (!Sandbox.Inside(file, Paths.Game) || Sandbox.Inside(file, Paths.Mods)) Unchecked?.Invoke(file);
            };
        }

        /// <summary>The libraries of the game and the system, and those the loader has brought along.</summary>
        public static bool IsOfGame(Assembly assembly) =>
            !(assembly is System.Reflection.Emit.AssemblyBuilder) && !string.IsNullOrEmpty(assembly.Location) && Sandbox.Inside(Path.GetFullPath(assembly.Location), Homes);

        /// <summary>The name a library of a mod gets in the sandbox: the usual one, and behind it something that belongs to this mod and this content.</summary>
        public static string UniqueName(string name, byte[] image, string key) => name + "~" + Hash(Encoding.UTF8.GetBytes(Hash(image) + key)).Substring(0, 12);

        /// <summary>The names in a text as the mod knows them.</summary>
        public static string PlainName(string text) => Regex.Replace(text, "~[0-9a-f]{12}", "");

        public static Assembly Load(byte[] image, Sandbox box) => Assembly.Load(Check(image, box));

        /// <summary>Runs an assembly that has been checked before.</summary>
        public static Assembly LoadSafe(byte[] safe, string id, Sandbox box)
        {
            Approved[new Guid(id)] = box;
            return Assembly.Load(safe);
        }

        /// <summary>The version of a library that may run in the sandbox.</summary>
        public static byte[] Check(byte[] image, Sandbox box)
        {
            CheckResult result = CheckLibrary(image, box.Key, box.Name, box.Folder);
            if (result.Safe == null) throw box.Refuse("code", "load a library that cannot be checked" + (result.Errors.Length > 0 ? ": " + result.Errors[0] : ""));
            Finding virus = result.Findings.FirstOrDefault(f => f.Virus);
            if (virus != null) throw box.Refuse("virus", virus.What);
            Approved[new Guid(result.Id)] = box;
            return result.Safe;
        }

        /// <summary>For functions that want the path of a library: that of the checked copy.</summary>
        public static string CheckFile(string path, Sandbox box)
        {
            byte[] image = File.ReadAllBytes(path);
            Check(image, box);
            return FileOf(image, box.Key) + ".dll";
        }

        private static string FileOf(byte[] image, string key) => Path.Combine(Paths.Cache, Hash(image) + "-" + Hash(Encoding.UTF8.GetBytes(key)).Substring(0, 8));

        /// <summary>Checks a library, or remembers what came out the last time.</summary>
        public static CheckResult CheckLibrary(byte[] image, string key, string name, string folder)
        {
            string file = FileOf(image, key);
            lock (Gate)
            {
                CheckResult known = Recall(file);
                if (known != null) return known;
                CheckResult result;
                try
                {
                    result = Checker.Check(new CheckJob { Name = name, Key = key, Folder = folder, Library = image, References = References, Libraries = LibrariesIn(folder) });
                }
                catch (Exception e)
                {
                    result = new CheckResult { Errors = new[] { e.GetType().Name + ": " + e.Message } };
                }
                Remember(file, result);
                return result;
            }
        }

        public static string[] LibrariesIn(string folder) => !Directory.Exists(folder) ? new string[0] :
            Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.Ordinal).ToArray();

        // ---- the cache: <file>.txt with the findings, <file>.dll with the safe version, <file>.original.dll ----

        public static CheckResult Recall(string file)
        {
            if (!File.Exists(file + ".txt")) return null;
            string[] lines = File.ReadAllLines(file + ".txt");
            if (lines.Length == 0 || lines[lines.Length - 1] != "end") return null; // the game was closed while writing
            var result = new CheckResult
            {
                Id = lines.FirstOrDefault(l => l.StartsWith("id "))?.Substring(3),
                Errors = lines.Where(l => l.StartsWith("error ")).Select(l => l.Substring(6)).ToArray(),
                Findings = lines.Where(l => l.StartsWith("found ")).Select(l => Finding.Parse(l.Substring(6))).ToList()
            };
            if (File.Exists(file + ".dll")) result.Safe = File.ReadAllBytes(file + ".dll");
            if (File.Exists(file + ".original.dll")) result.Original = File.ReadAllBytes(file + ".original.dll");
            return result;
        }

        public static void Remember(string file, CheckResult result)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            if (result.Safe != null) File.WriteAllBytes(file + ".dll", result.Safe);
            if (result.Original != null) File.WriteAllBytes(file + ".original.dll", result.Original);
            var lines = new List<string> { "id " + result.Id };
            lines.AddRange(result.Errors.Select(e => "error " + e.Replace('\n', ' ').Replace('\r', ' ')));
            lines.AddRange(result.Findings.Select(f => "found " + f.ToString().Replace('\n', ' ').Replace('\r', ' ')));
            lines.Add("end");
            File.WriteAllLines(file + ".txt", lines);
        }

        public static string Hash(byte[] data)
        {
            using (SHA256 sha = SHA256.Create()) return Hex(sha.ComputeHash(data));
        }

        public static string Hex(byte[] data)
        {
            var text = new StringBuilder(data.Length * 2);
            foreach (byte b in data) text.Append(b.ToString("x2"));
            return text.ToString();
        }
    }
}
