using System.IO;
using UnityEngine;

namespace EasyModLoader
{
    /// <summary>
    /// Functions the game had before 1.28. The compiler sends the calls of older mods here, see src/check/OldCode.cs.
    /// </summary>
    public static class OldGame
    {
        /// <summary>A mod made this object itself and wants it to become one of its items.</summary>
        public static void PerformMod(SpawnableAsset asset, GameObject instance) => GameBridge.ApplyAfterSpawn(asset, instance);
        public static void PerformMod(string asset, GameObject instance) => PerformMod(Find(asset), instance);

        public static void PerformAfterSpawn(SpawnableAsset asset, GameObject instance) => GameBridge.ApplyAfterSpawn(asset, instance);
        public static void PerformAfterSpawn(string asset, GameObject instance) => PerformAfterSpawn(Find(asset), instance);

        public static void PerformBeforeSpawn(SpawnableAsset asset, GameObject instance) => GameBridge.ApplyBeforeSpawn(asset, instance);
        public static void PerformBeforeSpawn(string asset, GameObject instance) => PerformBeforeSpawn(Find(asset), instance);

        private static SpawnableAsset Find(string name) => CatalogBehaviour.Main ? CatalogBehaviour.Main.GetSpawnable(name) : null;

        /// <summary>Contraptions are folders now; used to be called with the name alone, just before saving one.</summary>
        public static void SaveThumbnail(ObjectState[] states, string name)
        {
            string safe = Path.GetFileName(name ?? "");
            if (safe.Length == 0 || safe != name || safe.StartsWith(".")) throw new IOException("not a name for a contraption: " + name);
            var folder = new DirectoryInfo(Path.Combine(ContraptionSerialiser.SaveDirectory.FullName, safe));
            folder.Create();
            ContraptionSerialiser.SaveThumbnail(new ContraptionMetaData(safe)
            {
                Directory = folder,
                PathToThumbnail = Path.Combine(folder.FullName, safe + ContraptionSerialiser.ThumbnailExtension)
            }, states);
        }

        public static void SaveThumbnail(ContraptionMetaData contraption, ObjectState[] states)
        {
            string file = Path.GetFullPath(contraption.PathToThumbnail);
            if (!file.StartsWith(ContraptionSerialiser.SaveDirectory.FullName.TrimEnd('/', '\\') + Path.DirectorySeparatorChar, System.StringComparison.Ordinal) || !file.EndsWith(ContraptionSerialiser.ThumbnailExtension, System.StringComparison.Ordinal))
                throw new IOException("not a thumbnail of a contraption: " + file);
            ContraptionSerialiser.SaveThumbnail(contraption, states);
        }
    }
}
