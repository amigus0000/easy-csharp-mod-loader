// Stands in for the Assembly-CSharp.dll of an older game while library.cs is compiled: some of this has been renamed or removed since.
using System;
using UnityEngine;
public class SpawnableAsset : ScriptableObject { }
public class Category : ScriptableObject { }
public class Modification { public SpawnableAsset OriginalItem; public string NameOverride, DescriptionOverride; public Category CategoryOverride; public Action<GameObject> AfterSpawn; }
public struct ModAPI { public static void Register(Modification m) { } public static SpawnableAsset FindSpawnable(string n) => null; public static Category FindCategory(string n) => null; }
public class CatalogBehaviour : MonoBehaviour { public static void PerformMod(SpawnableAsset a, GameObject g) { } }
