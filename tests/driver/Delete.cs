using System;
using System.Collections;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TestDriver
{
    /// <summary>Deleting mods, in two starts of the game; "second.txt" tells them apart. run.sh has put the mods in place.</summary>
    public partial class Run
    {
        private static Type Of(string name) => ModLoaderRegistry.Loaders.Select(l => l.GetType().Assembly.GetType("EasyModLoader." + name)).First(t => t != null);
        private static object List() => ModLoaderRegistry.Loaders.First(l => l.GetType().Name == "ModList");
        private static void Remove(string name) { Mod mod = M(name); if (mod == null) Say("FAIL there is no " + name); else List().GetType().GetMethod("Remove", Any).Invoke(List(), new[] { Inner(mod) }); }
        private static string Waiting() => string.Join(",", ((IEnumerable)Field(Of("Settings").GetProperty("Current", Any).GetValue(null), "DeleteNext")).Cast<string>());
        private static bool Binned(string path) => File.Exists("Mods/.deleted/" + path);
        private static Button On(string mod, string label) => FindObjectsOfType<ModEntryUiBehaviour>().Where(e => e.Mod.Info.Name == mod).Select(e => Press(e, label)).FirstOrDefault(b => b);
        private static void CloseAll() { foreach (DialogBox box in FindObjectsOfType<DialogBox>()) box.Close(); }

        private IEnumerator Go()
        {
            string[] mods = { "Honest", "Inner", "Linked", "Virus", "notes.rar", "Features", "NeedsNet", "Subscribed" };
            string outside = File.ReadAllText("attack-target.txt").Trim();
            if (File.Exists("second.txt"))
            {
                yield return Until(() => M("NeedsNet") != null && M("Subscribed") != null, 30);
                yield return new WaitForSecondsRealtime(1);
                Check("what was in use is deleted at the next start", !Directory.Exists("Mods/Features") && Binned("Features/mod.json") && Waiting() == "");
                Check("a mod that was added again is still there", File.Exists("Mods/NeedsNet/mod.json"));
                Check("nothing deleted has come back: " + string.Join(", ", mods.Take(6).Where(n => M(n) != null)), mods.Take(6).All(n => M(n) == null));
                yield break;
            }
            File.WriteAllText("second.txt", "");

            yield return Until(() => mods.All(n => M(n) != null) && DialogBoxManager.Main, 30);
            Check("all mods are listed: " + string.Join(", ", mods.Where(n => M(n) == null)), mods.All(n => M(n) != null));
            Resources.FindObjectsOfTypeAll<TextMeshProUGUI>().Where(x => x.gameObject.scene.IsValid() && x.text.Trim().ToLower() == "mods").Select(x => x.GetComponentInParent<Button>()).First(x => x && x.isActiveAndEnabled).onClick.Invoke();
            yield return new WaitForSecondsRealtime(1);
            string[] without = mods.Where(n => !On(n, n == "Subscribed" ? "Unsubscribe" : "Delete")).ToArray();
            Check("every card has the button: " + string.Join(", ", without), without.Length == 0);
            Check("the loader itself cannot be deleted", !On("Easy C# Mod Loader", "Delete"));

            // after a week it is erased for good, but never what a link in it leads to
            Check("a deleted mod is erased after a week", !Directory.Exists("Mods/.deleted/Old") && File.Exists(Path.Combine(outside, "folder", "file.txt")));
            Check("and not before", Binned("New/mod.json"));

            M("Honest").Loader.Enable(M("Honest"));
            yield return Until(() => State(M("Honest")) == "Running" && Log("HONEST END"), 40);
            On("Honest", "Delete").onClick.Invoke();
            yield return null;
            Check("there is a question first", Box("Delete \"") && Box("Honest") && Directory.Exists("Mods/Honest"));
            Press(Box("Honest"), "Delete").onClick.Invoke();
            yield return new WaitForSecondsRealtime(0.3f);
            Check("a click made by code deletes nothing", Directory.Exists("Mods/Honest") && State(M("Honest")) == "Running" && Log("did not come from the mouse"));
            CloseAll();

            Mod honest = M("Honest");
            Remove("Honest");
            Check("a running mod is stopped, taken off the list and kept for a week", M("Honest") == null && !honest.IsEnabled && !Directory.Exists("Mods/Honest") && Binned("Honest/mod.json"));
            Check("its card is gone at once", !On("Honest", "Delete"));
            Remove("Inner");
            Check("the empty folder around a mod goes too", !Directory.Exists("Mods/Pack") && Binned("Inner/mod.json"));
            Remove("Linked");
            Check("of a linked folder only the link is deleted", !Directory.Exists("Mods/Linked") && File.Exists(Path.Combine(outside, "linked", "mod.json")));
            M("Virus").Loader.Enable(M("Virus"));
            yield return Until(() => State(M("Virus")) == "Dangerous", 30);
            yield return null;
            Check("the warning about a virus offers to delete it", Box("Virus") && Press(Box("Virus"), "Delete"));
            CloseAll();
            Remove("Virus");
            Remove("notes.rar");
            Check("a dangerous mod and an archive can be deleted", M("Virus") == null && M("notes.rar") == null && Binned("Virus/mod.json") && Binned("notes.rar"));

            object[] call = { "123456", false };
            Check("the function of Steam for it is there", Of("Removal").GetMethod("Subscription", Any).Invoke(null, call) is Func<System.Threading.Tasks.Task<bool>> && !(bool)call[1]);
            Remove("Subscribed");
            yield return Until(() => FindObjectsOfType<DialogBox>().Any(b => b.Title.Contains("unsubscribe on its page")), 10);
            Check("without Steam nobody is unsubscribed, and the player learns why", Box("unsubscribe on its page") && Log("not connected to Steam") && M("Subscribed") != null);
            CloseAll();

            // On Windows files in use cannot be moved. Here a file in the place of the folder has the same effect.
            Directory.Move("Mods/.deleted", "aside");
            File.WriteAllText("Mods/.deleted", "");
            Remove("Features");
            Check("what is in use waits for the next start: " + Waiting(), M("Features") == null && Directory.Exists("Mods/Features") && Waiting() == "Features" && Box("is using files"));
            Remove("NeedsNet");
            File.Delete("Mods/.deleted");
            Directory.Move("aside", "Mods/.deleted");
            Of("Archive").GetMethod("Copy", Any).Invoke(null, new object[] { Path.Combine(outside, "again", "NeedsNet", "mod.json") });
            Check("adding a mod again ends the waiting: " + Waiting(), Waiting() == "Features");
            yield return Until(() => M("NeedsNet") != null, 15);
            Check("and it is in the list again: " + State(M("NeedsNet")), State(M("NeedsNet")) == "Off");
            yield return new WaitForSecondsRealtime(6); // the loader has looked into the folders once more
            Check("nothing deleted has come back: " + string.Join(", ", mods.Take(6).Where(n => M(n) != null)), mods.Take(6).All(n => M(n) == null));
            string settings = File.ReadAllText("EasyModLoader/settings.json");
            Check("the settings have forgotten them", !settings.Contains("Honest") && !settings.Contains("Virus"));
        }
    }
}
