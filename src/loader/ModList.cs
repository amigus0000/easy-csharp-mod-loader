using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace EasyModLoader
{
    /// <summary>
    /// Plugs into the interface the game offers for mod loaders. The game finds the folders, shows the list and the Enable
    /// button; this class gets, checks and starts the mods.
    /// </summary>
    internal sealed class ModList : IModLoader, INamed
    {
        private readonly object gate = new object();
        private readonly List<CSharpMod> mods = new List<CSharpMod>();
        private readonly ConcurrentQueue<Action> mainThread = new ConcurrentQueue<Action>();
        private readonly Dictionary<Mod, ModEntryUiBehaviour> entries = new Dictionary<Mod, ModEntryUiBehaviour>();
        private readonly HashSet<string> gone = new HashSet<string>(); // deleted, but the files are there until the game has been closed
        private readonly SemaphoreSlim oneAtATime = new SemaphoreSlim(1);
        private readonly Mod card = Ui.CreateCard();
        private volatile bool listIsOld;

        public Folders Folders;

        public ModList() { card.Loader = this; }

        public string Name => Info.Name + " " + Info.Version; // in the game's own list of loaders

        public IEnumerable<CSharpMod> Running
        {
            get { lock (gate) return mods.Where(m => m.State == ModState.Running && m.Wanted).ToArray(); }
        }

        // ---- finding mods (the game calls this on a background thread) ----

        public Task<bool> TryLoadAsync(IModSource source, DirectoryInfo directory)
        {
            string key = KeyOf(directory);
            if (key == null) return Task.FromResult(false);
            lock (gate) if (gone.Contains(key)) return Task.FromResult(false);
            CSharpMod found;
            try
            {
                found = CSharpMod.Read(directory, key);
            }
            catch (Exception e)
            {
                Log.Error("cannot read mod '" + key + "': " + e.Message);
                found = CSharpMod.NotReadable(directory.FullName, key, e.Message);
            }
            if (found == null) return Task.FromResult(false);
            Take(found, source);
            return Task.FromResult(true);
        }

        private static string KeyOf(DirectoryInfo folder)
        {
            string path = folder.FullName.TrimEnd('/', '\\');
            string In(string root) => path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? path.Substring(root.Length + 1).Replace('\\', '/') : null;
            return In(Paths.Mods) ?? (In(Paths.Workshop) is string id ? "workshop/" + id : null); // from nowhere else
        }

        /// <summary>Adds a mod to the list or renews what is known about it, and checks it if it is switched on.</summary>
        private void Take(CSharpMod found, IModSource source)
        {
            CSharpMod mod;
            lock (gate)
            {
                mod = mods.FirstOrDefault(m => m.Key == found.Key);
                if (mod == null)
                {
                    mod = found;
                    mod.Mod = new Mod(mod.Info, this, source, new FileInfo(mod.Meta.MetaPath)) { Errors = mod.Broken == null ? new string[0] : mod.Problems };
                    mods.Add(mod);
                    Log.Info("found '" + mod.Meta.Name + "' in " + mod.Key);
                }
                else if (mod.Hash == found.Hash) return; // the game rescans the folders now and then
                else
                {
                    Log.Info("'" + found.Meta.Name + "' has changed on disk");
                    if (found.Broken != null || mod.Broken != null)
                    {
                        mod.State = found.Broken != null ? ModState.Failed : ModState.Off;
                        mod.Problems = found.Problems;
                        mod.Broken = found.Broken;
                        mod.Mod.Errors = found.Problems;
                    }
                    mod.Sources = found.Sources;
                    mod.Libraries = found.Libraries;
                    mod.Link = found.Link;
                    mod.Hash = found.Hash;
                    mod.Meta = found.Meta;
                    mod.Info = found.Info;
                    mod.Mod.Info = found.Info;
                    mod.Check = null;
                    mod.ThumbnailLoaded = false;
                }
            }
            if (mod.Wanted && mod.Broken == null) Begin(mod);
        }

        public bool IsBroken(string folder)
        {
            lock (gate) return mods.Any(m => m.Broken != null && m.Folder == folder);
        }

        /// <summary>Archives and folders in Mods/ that hold no mod: listed with the reason, instead of silently missing.</summary>
        public void ShowUnreadable(Dictionary<string, string> problems)
        {
            lock (gate) mods.RemoveAll(m => m.Broken != null && m.Key.StartsWith("unreadable:", StringComparison.Ordinal) && !problems.ContainsKey(m.Folder));
            foreach (KeyValuePair<string, string> problem in problems) Take(CSharpMod.NotReadable(problem.Key, "unreadable:" + problem.Key, problem.Value), Folders);
            listIsOld = true;
        }

        // ---- getting, checking and starting ----

        /// <summary>Gets the code if it is missing, checks everything in the background, then starts the mod on the main thread.</summary>
        private void Begin(CSharpMod mod)
        {
            if (mod.Link != null)
            {
                mod.State = ModState.Downloading;
                GitLink link = mod.Link;
                Later(() => Loader.Behaviour.StartCoroutine(link.Fetch(p => Progress(mod, p + "%"), problem => Fetched(mod, problem))));
                return;
            }
            mod.State = ModState.Checking;
            Task.Run(async () =>
            {
                await oneAtATime.WaitAsync();
                try { Prepare(mod); }
                finally { oneAtATime.Release(); }
            });
        }

        private void Fetched(CSharpMod mod, string problem)
        {
            if (problem != null)
            {
                Log.Error("could not get the code of '" + mod.Meta.Name + "': " + problem);
                mod.State = ModState.Failed;
                mod.Problems = new[] { Text.Say("The code of the mod could not be downloaded. ", "Не удалось скачать код мода. ") + problem };
                Refresh(mod);
                if (mod.Asked) { mod.Asked = false; Ui.ShowError(mod); }
                return;
            }
            Log.Info("got the code of '" + mod.Meta.Name + "' from " + mod.Link.Repository);
            TryLoadAsync(mod.Mod.Source, new DirectoryInfo(mod.Folder)); // reads the folder again and goes on
            Refresh(mod);
        }

        private void Progress(CSharpMod mod, string text)
        {
            mod.Progress = text;
            if (entries.TryGetValue(mod.Mod, out ModEntryUiBehaviour ui) && ui) Ui.Status(ui, mod);
        }

        private void Prepare(CSharpMod mod)
        {
            string hash = mod.Hash;
            CheckResult result = null;
            // Deep nesting in the code of a mod needs more room than a pool thread has.
            try { CrashGuard.Run(mod, CrashGuard.Checking, () => result = OnBigThread(() => ModCheck.Run(mod))); }
            catch (Exception e)
            {
                Log.Error("checking '" + mod.Meta.Name + "' failed: " + e);
                result = new CheckResult { Errors = new[] { e.Message } };
            }
            mainThread.Enqueue(() => Finish(mod, hash, result));
        }

        private static T OnBigThread<T>(Func<T> work)
        {
            T result = default(T);
            Exception problem = null;
            var thread = new Thread(() => { try { result = work(); } catch (Exception e) { problem = e; } }, 16 << 20) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal };
            thread.Start();
            thread.Join();
            return problem == null ? result : throw problem;
        }

        private void Finish(CSharpMod mod, string hash, CheckResult result)
        {
            if (mod.Hash != hash) return; // changed again meanwhile, a newer check is on its way
            bool asked = mod.Asked;
            mod.Asked = false;
            mod.Check = result;
            string[] allowed = Settings.AllowedFor(hash);
            Permissions.Kind[] open = Permissions.ToDecide(result.Findings);
            if (!mod.Wanted) mod.State = ModState.Off;
            else if (result.Errors.Length > 0)
            {
                mod.State = ModState.Failed;
                mod.Problems = result.Errors;
                Log.Error("'" + mod.Meta.Name + "' cannot run:\n" + string.Join("\n", result.Errors));
            }
            else if (result.Findings.Any(f => f.Virus))
            {
                mod.State = ModState.Dangerous;
                if (mod.Running != null) Stop(mod);
                Settings.SetEnabled(mod.Key, false);
                Log.Error("'" + mod.Meta.Name + "' is dangerous and will not run:\n" + string.Join("\n", result.Findings.Where(f => f.Virus).Select(f => f.Kind + ": " + f.What)));
            }
            else if (open.Length > 0 && allowed == null)
            {
                mod.State = ModState.Asking;
                if (mod.Running != null) Stop(mod);
                Log.Warn("'" + mod.Meta.Name + "' waits for a decision, it wants:\n" + string.Join("\n", result.Findings.Select(f => f.Kind + ": " + f.What)));
            }
            else Start(mod, result, allowed ?? new string[0]);

            mod.Meta.HasErrors = mod.State == ModState.Failed;
            mod.Meta.Errors = mod.Meta.HasErrors ? string.Join("\n", mod.Problems) : null;
            mod.Mod.Errors = mod.Meta.HasErrors ? mod.Problems : new string[0];
            Refresh(mod);
            if (!asked) return;
            if (mod.State == ModState.Asking) Ui.Ask(mod);
            if (mod.State == ModState.Dangerous) Ui.ShowDanger(mod);
        }

        private static void Start(CSharpMod mod, CheckResult result, string[] allowed)
        {
            if (mod.Meta.Active && mod.Running != null && mod.Running.Split(' ')[0] != mod.Hash) Stop(mod); // an older version of its code
            bool full = allowed.Contains(Settings.Everything);
            string copy = mod.Hash + (full ? " full" : " safe");
            try
            {
                mod.Box = full ? null : Sandbox.For(mod.Key, mod.Meta.Name, mod.Folder, allowed);
                Loading.Trusting |= full;
                if (mod.Running != copy)
                {
                    byte[] image = full ? result.Original : result.Safe;
                    mod.Assembly = full ? Assembly.Load(image) : Loading.LoadSafe(image, result.Id, mod.Box);
                    mod.EntryType = mod.Assembly.GetType(mod.Meta.EntryPoint) ?? throw new TypeLoadException(Text.Say("the entry point from mod.json does not exist: ", "не найдена точка входа из mod.json: ") + mod.Meta.EntryPoint);
                    mod.Running = copy;
                    ModLoader.ModScripts[mod.Meta] = new ModScript { AssemblyData = image, LoadedAssembly = mod.Assembly, RelativePath = mod.Folder, AbsoluteScriptPaths = mod.Sources };
                }
                mod.Meta.Active = true;
                ModLoader.LoadedMods.RemoveAll(m => m.MetaLocation == mod.Meta.MetaLocation);
                ModLoader.LoadedMods.Add(mod.Meta);
                mod.Problems = new string[0];
                mod.State = ModState.Running;
                GameBridge.Call(mod, "OnLoad");
                Log.Info("'" + mod.Meta.Name + "' is running " + (full ? "with full access" : "in its sandbox" + (allowed.Length > 0 ? ", allowed: " + string.Join(", ", allowed) : "")));
            }
            catch (Exception e)
            {
                mod.State = ModState.Failed;
                mod.Problems = new[] { e.Message };
                mod.Running = null;
                Log.Error("'" + mod.Meta.Name + "' could not be started: " + e);
            }
        }

        private static void Stop(CSharpMod mod)
        {
            if (mod.EntryType != null) GameBridge.Call(mod, "OnUnload");
            mod.Meta.Active = false;
            ModLoader.LoadedMods.Remove(mod.Meta);
        }

        /// <summary>A mod asks for a library by name: only checked ones of the mods that are switched on are handed out.</summary>
        public Assembly FindLibrary(string name, Assembly by)
        {
            string plain = Loading.PlainName(name);
            CSharpMod[] running;
            lock (gate) running = mods.Where(m => m.Wanted && m.Libraries != null && m.Libraries.Length > 0 && (m.Box != null || m.Running != null)).ToArray();
            Sandbox owner = Sandbox.OwnerOf(by);
            foreach (CSharpMod mod in running.OrderBy(m => owner != null && m.Box == owner ? 0 : 1))
            foreach (string file in mod.Libraries.Where(l => IsCalled(l, plain)))
            {
                try
                {
                    if (mod.Box == null) return Assembly.LoadFrom(file);
                    byte[] image = File.ReadAllBytes(file);
                    if (name == plain || name == Loading.UniqueName(plain, image, mod.Key)) return Loading.Load(image, mod.Box);
                }
                catch (Exception e) { Log.Error("library " + plain + " of '" + mod.Meta.Name + "': " + e.Message); }
            }
            return null;
        }

        private static bool IsCalled(string file, string name)
        {
            if (string.Equals(Path.GetFileNameWithoutExtension(file), name, StringComparison.OrdinalIgnoreCase)) return true;
            try { return string.Equals(AssemblyName.GetAssemblyName(file).Name, name, StringComparison.OrdinalIgnoreCase); }
            catch (Exception) { return false; } // not a .NET library
        }

        /// <summary>A map is about to start: wait for mods that are still being checked, so they take part.</summary>
        public void FinishChecking(TimeSpan limit)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            OnUpdate();
            while (clock.Elapsed < limit)
            {
                lock (gate) if (mods.All(m => m.State != ModState.Checking)) return;
                Thread.Sleep(20);
                OnUpdate();
            }
            Log.Warn("a mod is still being checked, it will be there on the next map load");
        }

        /// <summary>The mod whose folder a file lies in, or null.</summary>
        public CSharpMod Owner(string file)
        {
            lock (gate) return mods.FirstOrDefault(m => !m.IsFile && Sandbox.Inside(file, Path.GetFullPath(m.Folder)));
        }

        public CSharpMod Find(string key)
        {
            lock (gate) return mods.FirstOrDefault(m => m.Key == key);
        }

        // ---- the mod list ----

        public void Enable(Mod entry)
        {
            CSharpMod mod = Get(entry);
            if (mod == null || mod.State == ModState.Checking || mod.State == ModState.Downloading) return;
            if (mod.State == ModState.Asking && mod.Wanted) { Ui.Ask(mod); return; }
            if (mod.State == ModState.Dangerous) { Ui.ShowDanger(mod); return; }
            if (mod.Broken != null && !mod.IsFile && Directory.Exists(mod.Folder)) TryLoadAsync(mod.Mod.Source, new DirectoryInfo(mod.Folder)); // repaired meanwhile?
            if (mod.Broken != null) { Ui.ShowError(mod); return; }

            Settings.SetEnabled(mod.Key, true);
            mod.Asked = true;
            Begin(mod);
            NoticeMapReload();
        }

        /// <summary>The player has decided about a mod that wanted more than usual.</summary>
        public void Decide(CSharpMod mod, string[] allowed)
        {
            Settings.Allow(mod.Hash, allowed);
            Settings.SetEnabled(mod.Key, true);
            if (mod.State == ModState.Running) Stop(mod); // it starts anew under the new rules
            Begin(mod);
            Refresh(mod);
            NoticeMapReload();
        }

        public void Disable(Mod entry)
        {
            CSharpMod mod = Get(entry);
            if (mod == null) return;
            Settings.SetEnabled(mod.Key, false);
            if (mod.Broken != null) return;
            if (mod.State == ModState.Running) Stop(mod);
            if (mod.State != ModState.Dangerous) mod.State = ModState.Off;
            NoticeMapReload();
        }

        /// <summary>The player has pressed Delete and confirmed it.</summary>
        public void Remove(CSharpMod mod)
        {
            if (mod.State == ModState.Checking || mod.State == ModState.Downloading)
            {
                Ui.Tell(Text.Say("The mod is just being checked. Please try again in a moment.", "Мод как раз проверяется. Попробуйте ещё раз через несколько секунд."));
                return;
            }
            Disable(mod.Mod);
            if (mod.FromWorkshop) { Unsubscribe(mod); return; }
            bool later = false, link = mod.Exists && Removal.IsLink(mod.Folder);
            try { if (mod.Exists) Removal.Move(mod.Folder); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                if (link)
                {
                    Log.Warn("could not delete the link '" + mod.Key + "': " + e.Message);
                    Refresh(mod);
                    Ui.Tell(Text.Say("The link to this mod could not be deleted. The mod is switched off now. Please delete the link in the Mods folder yourself.",
                        "Ссылку на этот мод удалить не получилось. Мод выключен, а ссылку удалите в папке Mods сами."));
                    return;
                }
                Log.Warn("'" + mod.Key + "' is in use and will be deleted at the next start: " + e.Message);
                later = true;
                Settings.Change(s => s.DeleteNext.Add(mod.Folder.Substring(Paths.Mods.Length + 1)));
            }
            Drop(mod, later);
            if (later) Ui.Tell(Text.Say("The game is using files of this mod. It will be deleted at the next start of the game.", "Игра сейчас использует файлы этого мода. Он удалится при следующем запуске игры."));
        }

        /// <summary>A mod has been added. If one of this name was still waiting to be deleted, that was the one before.</summary>
        public void Welcome(string name)
        {
            lock (gate) gone.Remove(name);
            Settings.Change(s => s.DeleteNext.Remove(name));
        }

        private async void Unsubscribe(CSharpMod mod)
        {
            string problem = null;
            try
            {
                if (!await Removal.Unsubscribe(mod.Key.Substring("workshop/".Length))) problem = Text.Say("Steam refused", "Steam отказал");
            }
            catch (Exception e) { problem = (e.InnerException ?? e).Message; }
            Later(() =>
            {
                if (problem == null) { Drop(mod, true); return; }
                Log.Warn("could not unsubscribe from '" + mod.Key + "': " + problem);
                Refresh(mod);
                Ui.Tell(Text.Say("This did not work: ", "Не получилось: ") + problem + Text.Say(".\n\nThe mod is switched off now. You can unsubscribe on its page in Steam.", ".\n\nМод выключен. Отписаться можно на его странице в Steam."));
            });
        }

        /// <summary>Takes a mod off the list.</summary>
        private void Drop(CSharpMod mod, bool stillThere)
        {
            bool twin;
            lock (gate)
            {
                mods.Remove(mod);
                if (stillThere) gone.Add(mod.Key);
                twin = mods.Any(m => m.Hash == mod.Hash); // the same mod from the Workshop, which was not shown
            }
            Settings.Change(s =>
            {
                s.Enabled.Remove(mod.Key);
                s.Links.Remove(mod.Key);
                if (!twin) s.Allowed.Remove(mod.Hash);
            });
            Folders.Forget(mod.Folder);
            Log.Info("deleted '" + mod.Meta.Name + "' (" + mod.Key + ")");
            // Only hidden: the game still has the card in its list and clears it away when it builds that anew.
            if (entries.TryGetValue(mod.Mod, out ModEntryUiBehaviour ui) && ui) ui.gameObject.SetActive(false);
            entries.Remove(mod.Mod);
            if (twin) RefreshAll();
        }

        public bool IsEnabled(Mod entry)
        {
            if (ReferenceEquals(entry, card)) return true;
            CSharpMod mod = Get(entry);
            return mod != null && mod.Wanted && (mod.State == ModState.Running || mod.State == ModState.Checking || mod.State == ModState.Downloading);
        }

        public void OnCreateModEntryUi(Mod entry, ModEntryUiBehaviour ui)
        {
            if (ReferenceEquals(entry, card)) { Ui.DecorateCard(ui); return; }
            CSharpMod mod = Get(entry);
            if (mod == null) return;
            entries[entry] = ui;
            Ui.Decorate(ui, mod);
        }

        private static void NoticeMapReload()
        {
            if (CatalogBehaviour.Main) ModAPI.Notify(Text.Say("The change takes effect when you load a map again", "Изменение подействует, когда вы заново загрузите карту"));
        }

        public void Refresh(CSharpMod mod)
        {
            if (entries.TryGetValue(mod.Mod, out ModEntryUiBehaviour ui) && ui) ui.UpdateUi();
        }

        public void RefreshAll() => listIsOld = true;

        public Sprite GetThumbnail(Mod entry)
        {
            if (ReferenceEquals(entry, card)) return Ui.Logo();
            CSharpMod mod = Get(entry);
            if (mod == null) return null;
            if (mod.ThumbnailLoaded) return mod.Thumbnail;
            mod.ThumbnailLoaded = true;
            return mod.Thumbnail = Ui.LoadThumbnail(string.IsNullOrWhiteSpace(mod.Meta.ThumbnailPath) ? null : ModPaths.Find(mod.Folder, mod.Meta.ThumbnailPath), mod.Meta.Name);
        }

        // ---- the rest of IModLoader ----

        private CSharpMod Get(Mod entry)
        {
            lock (gate) return mods.FirstOrDefault(m => ReferenceEquals(m.Mod, entry));
        }

        public IEnumerable<Mod> GetMods()
        {
            lock (gate)
            {
                CSharpMod[] there = mods.Where(m => m.Exists).ToArray();
                // A subscribed mod that the player has also copied into Mods/ is shown once.
                var copied = new HashSet<string>(there.Where(m => !m.FromWorkshop).Select(m => m.Hash));
                return new[] { card }.Concat(there.Where(m => !m.FromWorkshop || m.Wanted || !copied.Contains(m.Hash)).Select(m => m.Mod)).ToArray();
            }
        }

        public bool TryGetModById(string id, out Mod mod)
        {
            lock (gate) mod = mods.FirstOrDefault(m => m.Info.Identifier == id)?.Mod;
            return mod != null;
        }

        public bool HasModWithId(string id) => TryGetModById(id, out _);

        public void Reload(Mod entry)
        {
            Disable(entry);
            Enable(entry);
        }

        public void Unload(Mod entry) => Disable(entry);
        public void OnLoadMap(Map map) { } // too early: the item catalog may not exist yet, see LoaderBehaviour

        /// <summary>For answers that arrive on another thread.</summary>
        public void Later(Action action) => mainThread.Enqueue(action);

        public void OnUpdate()
        {
            if (listIsOld)
            {
                listIsOld = false;
                ModLoaderRegistry.OnModLoaded.Invoke();
            }
            while (mainThread.TryDequeue(out Action action))
            {
                try { action(); }
                catch (Exception e) { Log.Error(e.ToString()); }
            }
        }

        public void Dispose() { }
    }
}
