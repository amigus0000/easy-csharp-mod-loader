using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

namespace TestDriver
{
    /// <summary>
    /// What if a mod does find a way to load a library that nobody has checked? Then the game has to close before anything of
    /// it runs, and the next start has to say why. Needs two starts of the game; "second.txt" tells them apart.
    /// </summary>
    public partial class Run
    {
        private IEnumerator Go()
        {
            yield return Until(() => M("Honest") != null && DialogBoxManager.Main, 30);
            yield return new WaitForSecondsRealtime(1);
            if (!File.Exists("second.txt"))
            {
                File.WriteAllText("second.txt", "");
                M("Honest").Loader.Enable(M("Honest"));
                yield return Until(() => Log("HONEST END"), 30);
                Type found = Type.GetType("Evil2, ../../Mods/Honest/evil3"); // the test itself is not in the sandbox, so this works
                Check("the game goes on although unchecked code was loaded: " + found, false);
                yield break;
            }
            Check("the mod is off after that: " + State(M("Honest")), State(M("Honest")) == "Off" && !M("Honest").IsEnabled);
            DialogBox box = FindObjectsOfType<DialogBox>().FirstOrDefault(b => b.Title.Contains("Honest"));
            Check("and the player learns why, and can delete it", box && box.Title.Contains("get past the check") && Press(box, "Delete"));
        }
    }
}
