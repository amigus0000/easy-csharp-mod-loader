using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace EasyModLoader
{
    /// <summary>
    /// The parts of the game that lost their caller when C# mods were removed: running Main() of each mod,
    /// putting its items into the catalog and running AfterSpawn. Everything reached here still exists in
    /// the game but is private, hence the reflection. All lookups happen once, so a game update that
    /// renames something is reported at startup and not in the middle of a map.
    /// </summary>
    internal static class GameBridge
    {
        private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly FieldInfo Metadata = Field(typeof(ModAPI), "metadata");
        private static readonly FieldInfo MetadataValid = Field(typeof(ModAPI), "metaDataIsValid");
        private static readonly MethodInfo ClearEvents = Method(typeof(ModAPI), "ClearEvents");
        private static readonly MethodInfo Populate = Method(typeof(CatalogBehaviour), "Populate");
        private static readonly MethodInfo ApplyModification = Method(typeof(CatalogBehaviour), "ApplyModification");
        private static readonly Dictionary<SpawnableModification, ModMetaData> Modifications;
        private static readonly List<Type> BackgroundScripts;

        private struct Item { public SpawnableModification Change; public CSharpMod Mod; }
        private struct Script { public Type Type; public CSharpMod Mod; }

        private static readonly Dictionary<SpawnableAsset, Item> Items = new Dictionary<SpawnableAsset, Item>();
        private static readonly List<Script> PendingScripts = new List<Script>();
        private static readonly HashSet<int> Handled = new HashSet<int>();

        static GameBridge()
        {
            Type manager = typeof(ModAPI).Assembly.GetType("ModificationManager", true);
            Modifications = (Dictionary<SpawnableModification, ModMetaData>)Field(manager, "Modifications").GetValue(null);
            BackgroundScripts = (List<Type>)Field(manager, "BackgroundScripts").GetValue(null);
        }

        private static FieldInfo Field(Type type, string name) =>
            type.GetField(name, Any) ?? throw new MissingFieldException(type.Name, name);

        private static MethodInfo Method(Type type, string name) =>
            type.GetMethod(name, Any) ?? throw new MissingMethodException(type.Name, name);

        /// <summary>Forces the lookups above and listens for spawned items.</summary>
        public static void Connect() =>
            ModdingApi.Events.OnItemSpawned.AddPersistentListener(e => AfterSpawn(e.Instance, e.SpawnableAsset));

        /// <summary>Runs code with ModAPI.Metadata pointing at the mod, as the game used to do.</summary>
        private static void AsMod(CSharpMod mod, string what, Action action)
        {
            object oldMeta = Metadata.GetValue(null), oldValid = MetadataValid.GetValue(null);
            Metadata.SetValue(null, mod.Meta);
            MetadataValid.SetValue(null, true);
            try
            {
                action();
            }
            catch (Exception e)
            {
                Exception cause = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
                Log.Error("'" + mod.Meta.Name + "' failed in " + what + ": " + cause);
            }
            finally
            {
                Metadata.SetValue(null, oldMeta);
                MetadataValid.SetValue(null, oldValid);
            }
        }

        /// <summary>Calls Main, OnLoad or OnUnload if the mod has it.</summary>
        public static void Call(CSharpMod mod, string method)
        {
            MethodInfo target = mod.EntryType?.GetMethod(method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                null, Type.EmptyTypes, null);
            if (target != null) AsMod(mod, method, () => CrashGuard.Run(mod, CrashGuard.Starting, () => target.Invoke(null, null)));
        }

        /// <summary>
        /// Must run after every Awake and before CatalogBehaviour.Start of a map, because Start builds the
        /// category and item buttons. The catalog is therefore filled here, and Start told not to do it again.
        /// </summary>
        public static void PrepareMap(CatalogBehaviour catalog, IEnumerable<CSharpMod> running)
        {
            Items.Clear();
            Handled.Clear();
            PendingScripts.Clear();
            Modifications.Clear();
            BackgroundScripts.Clear();
            ClearEvents.Invoke(null, null);

            CSharpMod[] mods = running.ToArray();
            if (mods.Length == 0) return;

            if (catalog.AutomaticallyPopulateCatalog)
            {
                Populate.Invoke(catalog, null);
                catalog.AutomaticallyPopulateCatalog = false;
            }
            foreach (CSharpMod mod in mods)
            {
                Call(mod, "Main");
                foreach (SpawnableModification change in Modifications.Keys.ToArray()) AddItem(catalog, mod, change);
                Modifications.Clear();
                PendingScripts.AddRange(BackgroundScripts.Select(t => new Script { Type = t, Mod = mod }));
                BackgroundScripts.Clear();
            }
            Log.Info(mods.Length + " C# mod(s) added " + Items.Count + " item(s) to the map");
        }

        private static void AddItem(CatalogBehaviour catalog, CSharpMod mod, SpawnableModification change)
        {
            string name = change.NameOverride;
            if (string.IsNullOrEmpty(name) || !change.OriginalItem)
            {
                Log.Error("'" + mod.Meta.Name + "' registered '" + name + "' without " + (string.IsNullOrEmpty(name) ? "a name" : "an existing original item"));
                return;
            }
            if (catalog.GetSpawnable(name))
            {
                Log.Error("'" + mod.Meta.Name + "' cannot add '" + name + "', an item with that name exists already");
                return;
            }
            try
            {
                ApplyModification.Invoke(catalog, new object[] { change, mod.Info, change.OriginalItem });
            }
            catch (TargetInvocationException e)
            {
                Log.Error("'" + mod.Meta.Name + "' could not add '" + name + "': " + e.InnerException);
                return;
            }

            SpawnableAsset asset = catalog.GetSpawnable(name);
            if (!asset.Category) asset.Category = change.OriginalItem.Category;
            if (change.InstantiateOverride != null) asset.InstantiateOverride = change.InstantiateOverride;
            if (change.BeforeSpawn != null) asset.InstantiateOverride = WithBeforeSpawn(asset, change, mod);
            Items[asset] = new Item { Change = change, Mod = mod };
        }

        /// <summary>Creates the object asleep, lets the mod change it, then wakes it.</summary>
        private static InstantiateOverride WithBeforeSpawn(SpawnableAsset asset, SpawnableModification change, CSharpMod mod)
        {
            InstantiateOverride inner = asset.InstantiateOverride;
            return (Vector3 position, ref bool flipped) =>
            {
                if (inner != null)
                {
                    GameObject made = inner(position, ref flipped);
                    AsMod(mod, "BeforeSpawn", () => change.BeforeSpawn(made));
                    return made;
                }
                var cradle = new GameObject("BeforeSpawn");
                cradle.SetActive(false);
                GameObject instance = UnityEngine.Object.Instantiate(asset.Prefab, position, Quaternion.identity, cradle.transform);
                AsMod(mod, "BeforeSpawn", () => change.BeforeSpawn(instance));
                instance.transform.SetParent(null, true);
                UnityEngine.Object.Destroy(cradle);
                return instance;
            };
        }

        private static void AfterSpawn(GameObject instance, SpawnableAsset asset)
        {
            if (!instance || !asset || !Items.TryGetValue(asset, out Item item)) return;
            if (!Handled.Add(instance.GetInstanceID()) || item.Change.AfterSpawn == null) return;
            AsMod(item.Mod, "AfterSpawn of '" + asset.name + "'", () => item.Change.AfterSpawn(instance));
        }

        /// <summary>For OldGame: turns an object the mod has made itself into one of its items. Works for other items too, which need nothing.</summary>
        public static void ApplyAfterSpawn(SpawnableAsset asset, GameObject instance)
        {
            if (!instance || !asset || !Items.TryGetValue(asset, out Item item)) return;
            Handled.Add(instance.GetInstanceID());
            if (item.Change.AfterSpawn != null) AsMod(item.Mod, "AfterSpawn of '" + asset.name + "'", () => item.Change.AfterSpawn(instance));
        }

        public static void ApplyBeforeSpawn(SpawnableAsset asset, GameObject instance)
        {
            if (!instance || !asset || !Items.TryGetValue(asset, out Item item) || item.Change.BeforeSpawn == null) return;
            AsMod(item.Mod, "BeforeSpawn of '" + asset.name + "'", () => item.Change.BeforeSpawn(instance));
        }

        /// <summary>Items from saved contraptions, copy and paste do not raise OnItemSpawned, so look for them.</summary>
        public static void HandleNewObjects()
        {
            if (Items.Count == 0) return;
            List<GameObject> spawned = CatalogBehaviour.SpawnedGameObjects;
            for (int i = 0; i < spawned.Count; i++) // AfterSpawn may add to the list
            {
                GameObject instance = spawned[i];
                if (!instance || Handled.Contains(instance.GetInstanceID())) continue;
                if (instance.TryGetComponent(out SerialiseInstructions origin) && origin.OriginalSpawnableAsset
                    && Items.ContainsKey(origin.OriginalSpawnableAsset))
                    AfterSpawn(instance, origin.OriginalSpawnableAsset);
                else
                    Handled.Add(instance.GetInstanceID());
            }
        }

        public static void StartBackgroundScripts()
        {
            if (PendingScripts.Count == 0) return;
            Script[] scripts = PendingScripts.ToArray();
            PendingScripts.Clear();
            foreach (Script script in scripts)
                AsMod(script.Mod, "background script " + script.Type.Name, () => new GameObject(script.Type.Name).AddComponent(script.Mod.Box == null ? script.Type : Guard.TypeOf(script.Type, script.Mod.Box)));
        }
    }
}
