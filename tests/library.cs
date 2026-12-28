// Compiled into tests/mods/Honest/Runtime/library.dll, against an old name of a class the game has renamed since.
using System.IO;
using UnityEngine;

namespace Library
{
    public static class Mod
    {
        public static string Hello(string folder) => File.ReadAllText(folder + "\\SPRITES\\text.txt") + " from the library";
        public static void Main() => ModAPI.Register(new Modification { OriginalItem = ModAPI.FindSpawnable("Brick"), NameOverride = "Library Brick", DescriptionOverride = "d", CategoryOverride = ModAPI.FindCategory("Misc."), AfterSpawn = g => Debug.Log("HONEST library item spawned") });
        public static void OldGame() { CatalogBehaviour.PerformMod(null, null); }
    }
}
