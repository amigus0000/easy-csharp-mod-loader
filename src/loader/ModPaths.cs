using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;

namespace EasyModLoader
{
    internal static class ModPaths
    {
        private static readonly ConcurrentDictionary<string, string> Known = new ConcurrentDictionary<string, string>();

        /// <summary>Full path of an existing file or folder below "root", whatever its letter case and slashes, or null.</summary>
        public static string Find(string root, string relative)
        {
            string path = relative.Replace('\\', '/'), exact = Path.GetFullPath(Path.Combine(root, path));
            root = Path.GetFullPath(root).TrimEnd('/', '\\');
            // Not even looked for: on Windows a look at \\computer\share already tells that computer who the player is.
            if (exact != root && !exact.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) return null;
            if (File.Exists(exact) || Directory.Exists(exact)) return exact;
            if (Known.TryGetValue(exact, out string known) && (File.Exists(known) || Directory.Exists(known))) return known;

            string current = root;
            foreach (string part in exact.Substring(root.Length).Split('/', '\\'))
            {
                if (part.Length == 0) continue;
                string next = Path.Combine(current, part);
                if (!File.Exists(next) && !Directory.Exists(next))
                {
                    if (!Directory.Exists(current)) return null;
                    next = Directory.EnumerateFileSystemEntries(current).FirstOrDefault(e => string.Equals(Path.GetFileName(e), part, StringComparison.OrdinalIgnoreCase));
                    if (next == null) return null;
                }
                current = next;
            }
            return Known[exact] = current;
        }
    }
}
