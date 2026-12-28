using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Events;

namespace EasyModLoader
{
    /// <summary>
    /// The mods the game itself overlooks: C# mods from Workshop subscriptions, mods one folder too deep in Mods/, and .zip
    /// files in Mods/, which are unpacked. Looks again every few seconds, so a new subscription shows up without a restart.
    /// </summary>
    internal sealed class Folders : IModSource
    {
        private const float Pause = 5;

        public UnityEvent OnChange { get; } = new UnityEvent();

        private readonly ModList loader;
        private volatile DirectoryInfo[] folders = new DirectoryInfo[0];
        private HashSet<string> seen; // one line for each folder; when they change, the game has to read the mods again
        private readonly ConcurrentDictionary<string, bool> deleted = new ConcurrentDictionary<string, bool>();
        private volatile bool changed;
        private Task look;
        private float next = Pause;

        public Folders(ModList loader)
        {
            this.loader = loader;
            look = Task.Run(() => Look(false));
        }

        public void Initialise() { }

        public IEnumerable<DirectoryInfo> GetFolders()
        {
            look.Wait(); // only the first time is there anything to wait for
            return folders;
        }

        public void LookAgain() => next = 0;

        /// <summary>The player has deleted this folder here, so that it is missing is no news.</summary>
        public void Forget(string path) => deleted[path] = true;

        public void OnUpdate()
        {
            if (changed)
            {
                changed = false;
                OnChange.Invoke();
            }
            if (!look.IsCompleted || Time.realtimeSinceStartup < next) return;
            next = Time.realtimeSinceStartup + Pause;
            look = Task.Run(() => Look(true));
        }

        private void Look(bool later)
        {
            var found = new List<DirectoryInfo>();
            var problems = new Dictionary<string, string>();
            var state = new List<string>();
            try
            {
                Directory.CreateDirectory(Paths.Mods);
                foreach (string file in Directory.GetFiles(Paths.Mods).OrderBy(f => f, StringComparer.Ordinal))
                {
                    switch (Path.GetExtension(file).ToLowerInvariant())
                    {
                        case ".zip":
                            if (later && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromSeconds(3)) break; // still being copied
                            try
                            {
                                Archive.Unpack(file);
                                string done = file + ".unpacked";
                                if (File.Exists(done)) File.Delete(done);
                                File.Move(file, done);
                            }
                            catch (Exception e) { problems[file] = e.Message; }
                            break;
                        case ".rar": case ".7z":
                            problems[file] = Text.Say("Unpack this archive yourself, only .zip files are opened automatically.",
                                "Распакуйте этот архив сами: автоматически открываются только .zip.");
                            break;
                    }
                }
                foreach (DirectoryInfo folder in new DirectoryInfo(Paths.Mods).GetDirectories().Where(d => !d.Name.StartsWith(".")))
                {
                    if (File.Exists(Path.Combine(folder.FullName, "mod.json")))
                    {
                        if (IsCSharp(folder)) state.Add(StateOf(folder)); // the game finds it by itself, but only looks every 30 seconds
                        continue;
                    }
                    DirectoryInfo[] inside = Inside(folder, 3).ToArray();
                    found.AddRange(inside.Where(IsCSharp));
                    if (inside.Length == 0 && CSharpMod.HasScripts(folder))
                        problems[folder.FullName] = Text.Say("mod.json is missing. Copy the whole mod folder again.", "Не хватает файла mod.json. Скопируйте папку мода целиком ещё раз.");
                }
                if (Settings.Current.WorkshopMods && Directory.Exists(Paths.Workshop))
                    found.AddRange(new DirectoryInfo(Paths.Workshop).GetDirectories().Where(IsCSharp));
            }
            catch (Exception e) { Log.Warn("could not look for mods: " + e.Message); }

            folders = found.OrderBy(d => d.FullName, StringComparer.Ordinal).ToArray();
            var now = new HashSet<string>(state.Concat(found.Select(StateOf)).Concat(problems.Select(p => p.Key + "|" + p.Value)));
            foreach (string path in deleted.Keys.Where(p => !now.Any(l => l.StartsWith(p + "|", StringComparison.Ordinal))))
            {
                seen?.RemoveWhere(l => l.StartsWith(path + "|", StringComparison.Ordinal));
                deleted.TryRemove(path, out _); // if it comes back, that is news again
            }
            if (seen != null && now.SetEquals(seen)) return;
            seen = now;
            loader.ShowUnreadable(problems);
            if (later) changed = true;
        }

        private string StateOf(DirectoryInfo folder)
        {
            string link = ModPaths.Find(folder.FullName, "git_link.text"), state = folder.FullName + "|" + File.GetLastWriteTimeUtc(ModPaths.Find(folder.FullName, "mod.json")).Ticks;
            if (link != null) state += "+" + File.GetLastWriteTimeUtc(link).Ticks;
            // perhaps it was only half copied
            return loader.IsBroken(folder.FullName) ? state + "/" + folder.EnumerateFiles("*", SearchOption.AllDirectories).Count() : state;
        }

        private static IEnumerable<DirectoryInfo> Inside(DirectoryInfo folder, int depth)
        {
            if (ModPaths.Find(folder.FullName, "mod.json") != null) return new[] { folder };
            return depth == 0 ? Enumerable.Empty<DirectoryInfo>() : folder.GetDirectories().SelectMany(d => Inside(d, depth - 1));
        }

        /// <summary>Contraptions and Lua mods from the Workshop are the game's own business.</summary>
        private static bool IsCSharp(DirectoryInfo folder)
        {
            string file = ModPaths.Find(folder.FullName, "mod.json");
            return file != null && File.ReadAllText(file).IndexOf(".cs\"", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public void Dispose() { }
    }
}
