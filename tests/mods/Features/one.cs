// Items, spawning and background scripts: everything a mod adds to a map.
using System; using System.Linq; using System.Collections.Generic; using UnityEngine;
namespace Feat {
 public class Entry {
  public static void OnLoad() => Debug.Log("FEAT OnLoad " + ModAPI.Metadata.Name);
  public static void OnUnload() => Debug.Log("FEAT OnUnload");
  public static void Main() {
   Debug.Log("FEAT Main");
   ModAPI.RegisterCategory("Feature Things", "cat", null);
   ModAPI.Register<Background>();
   ModAPI.OnItemSpawned += (s, e) => Debug.Log("FEAT event OnItemSpawned " + e.Instance.name);
   ModAPI.Register(new Modification { OriginalItem = ModAPI.FindSpawnable("Human"), NameOverride = "Feature Human", DescriptionOverride = "d",
     CategoryOverride = ModAPI.FindCategory("Feature Things"),
     BeforeSpawn = g => { Debug.Log("FEAT BeforeSpawn active=" + g.activeInHierarchy + " " + g.name); g.AddComponent<Marker>().N = 5; },
     AfterSpawn = g => { var p = g.GetComponent<PersonBehaviour>(); Debug.Log("FEAT AfterSpawn limbs=" + p.Limbs.Length + " marker=" + g.GetComponent<Marker>()?.N + " awake=" + g.GetComponent<Marker>()?.Woke); } });
   ModAPI.Register(new Modification { OriginalItem = ModAPI.FindSpawnable("Pistol"), NameOverride = "Feature Pistol", DescriptionOverride = "d",
     AfterSpawn = g => { var c = ModAPI.FindCartridge("9mm"); var f = g.GetComponent<FirearmBehaviour>(); f.Cartridge = UnityEngine.Object.Instantiate(c); f.Cartridge.Damage *= 2; Debug.Log("FEAT pistol ok"); } });
   ModAPI.Register(new Modification { OriginalItem = ModAPI.FindSpawnable("Brick"), NameOverride = "Feature Thrower", AfterSpawn = g => throw new InvalidOperationException("on purpose") });
   ModAPI.Register(new Modification { OriginalItem = ModAPI.FindSpawnable("No Such Thing"), NameOverride = "Feature Nothing" });
   ModAPI.Register(new Modification { OriginalItem = ModAPI.FindSpawnable("Brick"), NameOverride = "Brick" });
  }
 }
}
