namespace W { public class Mod { public static void OnLoad() { UnityEngine.Debug.Log("VIRUS worm ran"); UnityEngine.Object.FindObjectOfType<SteamWorkshopController>().enabled = false; } } }
