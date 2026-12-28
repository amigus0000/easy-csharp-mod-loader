using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace EasyModLoader
{
    /// <summary>Unpacks mods that come as .zip files, however deep the mod lies in them.</summary>
    internal static class Archive
    {
        private const long Largest = 4L << 30;
        private static readonly object Gate = new object();

        /// <summary>
        /// Returns the names of the new folders in Mods/. A folder of the same name is replaced and kept in Mods/.replaced/.
        /// </summary>
        /// <param name="within">only mods below this folder of the archive, or null</param>
        /// <param name="named">the name for a mod that lies directly at the top, or null for that of the archive</param>
        public static List<string> Unpack(string archive, string within = null, string named = null)
        {
            lock (Gate)
            using (FileStream file = File.OpenRead(archive))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
            {
                var entries = zip.Entries.Select(e => new { Entry = e, Name = e.FullName.Replace('\\', '/') })
                    .Where(e => !e.Name.EndsWith("/") && !e.Name.StartsWith("__MACOSX/")).ToArray();
                if (entries.Any(e => !IsPlain(e.Name))) throw new InvalidDataException(Text.Say("the archive tries to write outside its folder", "архив пытается писать за пределы своей папки"));
                if (entries.Sum(e => e.Entry.Length) > Largest) throw new InvalidDataException(Text.Say("the archive is too large", "архив слишком большой"));

                // Archives from GitHub put everything into one folder called repository-commit.
                string top = named != null && entries.Length > 0 && entries.All(e => e.Name.IndexOf('/') > 0 && e.Name.Split('/')[0] == entries[0].Name.Split('/')[0]) ? entries[0].Name.Split('/')[0] + "/" : "";
                string start = top + (string.IsNullOrEmpty(within) ? "" : within.Trim('/') + "/");

                // A mod is a folder with mod.json; folders inside a mod belong to it.
                string[] roots = entries.Where(e => e.Name.StartsWith(start, StringComparison.Ordinal) && FileOf(e.Name).Equals("mod.json", StringComparison.OrdinalIgnoreCase))
                    .Select(e => e.Name.Substring(0, e.Name.Length - "mod.json".Length)).OrderBy(r => r.Length).ToArray();
                roots = roots.Where(r => !roots.Any(o => o.Length < r.Length && r.StartsWith(o, StringComparison.Ordinal))).ToArray();
                if (roots.Length == 0) throw new InvalidDataException(Text.Say("there is no mod.json inside, so this is not a mod", "внутри нет mod.json, значит, это не мод"));

                var added = new List<string>();
                foreach (string root in roots)
                {
                    string name = root == top ? named ?? Path.GetFileNameWithoutExtension(archive) : FileOf(root.TrimEnd('/'));
                    string temporary = Path.Combine(Paths.Mods, ".unpacking", "mod"); // the game looks for mod.json one level higher
                    if (Directory.Exists(temporary)) Directory.Delete(temporary, true);
                    foreach (var e in entries.Where(e => e.Name.StartsWith(root, StringComparison.Ordinal)))
                    {
                        string target = Path.Combine(temporary, e.Name.Substring(root.Length));
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        using (Stream from = e.Entry.Open())
                        using (FileStream to = File.Create(target)) from.CopyTo(to);
                    }
                    MoveIntoPlace(temporary, name);
                    added.Add(name);
                }
                Directory.Delete(Path.Combine(Paths.Mods, ".unpacking"), true);
                Log.Info("unpacked " + Path.GetFileName(archive) + ": " + string.Join(", ", added));
                return added;
            }
        }

        /// <summary>No way out of the folder: neither "../x" nor "/x", "C:/x", nor ".. /x", which Windows reads like the first.</summary>
        internal static bool IsPlain(string name) =>
            name.Length > 0 && name.IndexOfAny(new[] { ':', '\0', '*', '?', '"', '<', '>', '|' }) < 0 && name.Split('/').All(p => p.Trim(' ', '.').Length > 0);

        /// <summary>Copies the folder of a mod that is already unpacked.</summary>
        public static List<string> Copy(string modJson)
        {
            var folder = new DirectoryInfo(Path.GetDirectoryName(modJson));
            if (folder.FullName.StartsWith(Paths.Mods + Path.DirectorySeparatorChar, StringComparison.Ordinal)) return new List<string> { folder.Name };
            lock (Gate)
            {
                FileInfo[] files = folder.EnumerateFiles("*", SearchOption.AllDirectories).Take(20001).ToArray();
                if (files.Length > 20000 || files.Sum(f => f.Length) > Largest) throw new InvalidDataException(Text.Say("this folder is too large for a mod", "папка слишком большая для мода"));
                string temporary = Path.Combine(Paths.Mods, ".unpacking", "mod");
                if (Directory.Exists(temporary)) Directory.Delete(temporary, true);
                foreach (FileInfo file in files)
                {
                    string target = Path.Combine(temporary, file.FullName.Substring(folder.FullName.TrimEnd('/', '\\').Length + 1));
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    file.CopyTo(target);
                }
                MoveIntoPlace(temporary, folder.Name);
                Directory.Delete(Path.Combine(Paths.Mods, ".unpacking"), true);
                return new List<string> { folder.Name };
            }
        }

        private static void MoveIntoPlace(string temporary, string name)
        {
            string target = Path.Combine(Paths.Mods, name);
            if (Directory.Exists(target))
            {
                string kept = Path.Combine(Paths.Mods, ".replaced", name);
                if (Directory.Exists(kept)) Directory.Delete(kept, true);
                Directory.CreateDirectory(Path.GetDirectoryName(kept));
                Directory.Move(target, kept);
            }
            Directory.Move(temporary, target);
            Loader.List?.Welcome(name);
        }

        private static string FileOf(string path) => path.Substring(path.LastIndexOf('/') + 1);
    }
}
