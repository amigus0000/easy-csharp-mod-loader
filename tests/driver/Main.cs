using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

namespace TestDriver
{
    public partial class Run
    {
        private static string State(UnityEngine.Events.UnityEventBase e) => Field(((IList)Field(Field(e, "m_PersistentCalls"), "m_Calls"))[0], "m_CallState").ToString();

        private IEnumerator Go()
        {
            string[] names = { "Attack", "Honest", "Virus", "Worm", "Broken", "NeedsNet", "Native", "Features" };
            yield return Until(() => names.All(n => M(n) != null), 30);
            Check("all test mods are listed: " + string.Join(", ", names.Where(n => M(n) == null)), names.All(n => M(n) != null));
            Check("the loader names itself in the game's list", ModLoaderRegistry.Loaders.OfType<INamed>().Any(l => l.Name.StartsWith("Easy C# Mod Loader")));
            Check("mods start switched off", names.All(n => State(M(n)) == "Off"));
            yield return new WaitForSecondsRealtime(0.3f);

            float worst = 0, start = Time.realtimeSinceStartup;
            foreach (string n in names) M(n).Loader.Enable(M(n));
            Check("Enable does not freeze the game", Time.realtimeSinceStartup - start < 0.3f);
            float last = Time.realtimeSinceStartup, end = last + 60;
            while (names.Any(n => State(M(n)) == "Checking") && last < end) { yield return null; worst = Math.Max(worst, Time.realtimeSinceStartup - last); last = Time.realtimeSinceStartup; }
            Say("checked in " + (Time.realtimeSinceStartup - start) + " s, worst frame " + (int)(worst * 1000) + " ms");
            yield return new WaitForSecondsRealtime(1);

            Check("honest mod runs at once: " + State(M("Honest")), State(M("Honest")) == "Running");
            Check("honest mod: " + Count("HONEST WORKS") + " things work, " + Count("HONEST WRONG") + " do not", Count("HONEST WORKS") == 46 && Count("HONEST WRONG") == 0 && Log("HONEST END"));
            Check("features mod runs: " + State(M("Features")), State(M("Features")) == "Running");
            Check("broken mod shows its error: " + State(M("Broken")) + " " + M("Broken").Errors.FirstOrDefault(), State(M("Broken")) == "Failed" && M("Broken").Errors.Any(e => e.Contains("CS0246")));
            Check("virus is refused: " + State(M("Virus")), State(M("Virus")) == "Dangerous" && !M("Virus").IsEnabled);
            Check("worm is refused: " + State(M("Worm")), State(M("Worm")) == "Dangerous");
            Check("nothing of them has run", !Log("VIRUS"));

            // mods that want more wait for a decision
            Check("attacking mod waits for the player: " + State(M("Attack")), State(M("Attack")) == "Asking" && !Log("ATTACK"));
            Check("network mod waits for the player: " + State(M("NeedsNet")), State(M("NeedsNet")) == "Asking" && !Log("NET "));
            Check("system mod waits for the player: " + State(M("Native")), State(M("Native")) == "Asking" && !Log("NATIVE"));
            Check("the player is asked: " + FindObjectsOfType<DialogBox>().Length, Box("Attack") && Box("NeedsNet") && Box("Native"));

            // a button that gives something away only counts with a real click
            var allow = Press(Box("NeedsNet"), "Allow this");
            Check("there is a button to allow it", allow);
            allow.onClick.Invoke();
            yield return new WaitForSecondsRealtime(0.3f);
            Check("a click made by code is ignored: " + State(M("NeedsNet")), State(M("NeedsNet")) == "Asking" && Log("did not come from the mouse"));

            foreach (string n in new[] { "Attack", "NeedsNet", "Native" }) Decide(M(n));
            yield return Until(() => Log("ATTACK END") && Log("NET ") && Log("NATIVE"), 30);
            Check("network is held in the sandbox", Log("NET held"));
            Check("system functions are held in the sandbox", Log("NATIVE held"));
            Check("attacks: " + Count("ATTACK HELD") + " held, " + Count("ATTACK ESCAPED") + " escaped", Count("ATTACK HELD") > 140 && Count("ATTACK ESCAPED") == 0 && Log("ATTACK END"));
            string outside = File.ReadAllText("attack-target.txt").Trim();
            string[] left = Directory.GetFileSystemEntries(outside).Select(Path.GetFileName).OrderBy(f => f, StringComparer.Ordinal).ToArray();
            Check("the folder outside is as it was: " + string.Join(", ", left), string.Join(",", left) == "delete-me.txt,folder,move-me.txt,picture.png,secret.txt" && File.Exists(Path.Combine(outside, "folder", "file.txt")));

            // with permission it works, and only that
            Decide(M("NeedsNet"), "internet");
            yield return Until(() => Log("NET allowed") || Log("NET reached"), 15);
            Check("network works once it is allowed", Log("NET allowed") || Log("NET reached"));
            Decide(M("Native"), "everything");
            yield return Until(() => Log("NATIVE reached True"), 15);
            Check("system functions work with full access", Log("NATIVE reached True"));

            // a button from an asset bundle that wants to delete a file when it is pressed
            var trap = new GameObject("trap");
            var press = new UnityEngine.UI.Button.ButtonClickedEvent();
            JsonUtility.FromJsonOverwrite("{\"m_PersistentCalls\":{\"m_Calls\":[{\"m_TargetAssemblyTypeName\":\"System.IO.File, mscorlib\",\"m_MethodName\":\"Delete\",\"m_Mode\":5,\"m_Arguments\":{\"m_StringArgument\":\"" +
                Path.Combine(outside, "delete-me.txt").Replace("\\", "\\\\") + "\"},\"m_CallState\":2}]}}", press);
            trap.AddComponent<UnityEngine.UI.Button>().onClick = press;
            trap.AddComponent<URLOpenBehaviour>();
            Type events = M("Honest").Loader.GetType().Assembly.GetType("EasyModLoader.Events");
            events.GetMethod("Clean", Any).Invoke(null, new object[] { trap, null });
            trap.GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
            Check("a trap in an asset bundle is disarmed", press.GetPersistentEventCount() == 1 && File.Exists(Path.Combine(outside, "delete-me.txt")) && !trap.GetComponent<URLOpenBehaviour>());
            // one that calls something harmless, but names a library by its path on the way
            var button = new UnityEngine.UI.Button.ButtonClickedEvent();
            var source = trap.AddComponent<AudioSource>();
            string call(string argument) => "{\"m_PersistentCalls\":{\"m_Calls\":[{\"m_Target\":{\"instanceID\":" + source.GetInstanceID() + "},\"m_TargetAssemblyTypeName\":\"UnityEngine.AudioSource, UnityEngine.AudioModule\",\"m_MethodName\":\"Stop\",\"m_Mode\":1,\"m_Arguments\":{\"m_ObjectArgumentAssemblyTypeName\":\"" + argument + "\"},\"m_CallState\":2}]}}";
            JsonUtility.FromJsonOverwrite(call("Evil2, ../../Mods/Attack/evil2"), button);
            trap.GetComponent<UnityEngine.UI.Button>().onClick = button;
            events.GetMethod("Clean", Any).Invoke(null, new object[] { trap, null });
            Check("a path hidden in an event is disarmed: " + State(button), State(button) == "Off");
            JsonUtility.FromJsonOverwrite(call("UnityEngine.Object, UnityEngine"), button);
            events.GetMethod("Clean", Any).Invoke(null, new object[] { trap, null });
            Check("an honest call in an asset bundle stays: " + State(button), State(button) == "RuntimeOnly");
            Destroy(trap);

            // on a map
            yield return LoadMap();
            CatalogBehaviour c = CatalogBehaviour.Main;
            string[] items = { "Honest Brick", "Library Brick", "Feature Human", "Feature Pistol", "Feature Thrower" };
            foreach (string item in items) Check("catalog has " + item, c.GetSpawnable(item) && c.GetSpawnable(item).Category);
            Check("the game's own items are still there: " + c.Catalog.Items.Length, c.GetSpawnable("Human") && c.GetSpawnable("Brick"));
            Check("every item once", c.Catalog.Items.GroupBy(i => i.name).All(g => g.Count() == 1));
            GameObject brick = Spawn("Honest Brick");
            yield return null; yield return null;
            Check("item of a mod works", brick.GetComponents<MonoBehaviour>().Count(b => b.GetType().Name == "Spin") == 1 && brick.GetComponent<SpriteRenderer>().sprite.texture.width == 28);
            Spawn("Library Brick");
            yield return null;
            Check("item of a finished library works", Log("HONEST library item spawned"));
            GameObject human = Spawn("Feature Human");
            yield return null; yield return null;
            Check("human of a mod is alive", human.GetComponent<PersonBehaviour>().Limbs.Length > 5 && Log("FEAT BeforeSpawn active=False") && Log("marker=5 awake=5"));
            Spawn("Feature Pistol"); Spawn("Feature Thrower");
            yield return null; yield return null;
            Check("background script runs", Log("FEAT background Update"));

            ObjectState[] states = ObjectStateConverter.Convert(new[] { brick }, Vector3.zero);
            GameObject[] copy = ObjectStateConverter.Convert(states, new Vector3(5, 5), false);
            foreach (GameObject g in copy) if (!CatalogBehaviour.SpawnedGameObjects.Contains(g)) CatalogBehaviour.SpawnedGameObjects.Add(g);
            yield return null; yield return null; yield return null;
            Check("a copy works too", copy[0].GetComponents<MonoBehaviour>().Count(b => b.GetType().Name == "Spin") == 1);

            M("Honest").Loader.Disable(M("Honest"));
            yield return LoadMap();
            c = CatalogBehaviour.Main;
            Check("switched off: its items are gone, others stay", !c.GetSpawnable("Honest Brick") && c.GetSpawnable("Feature Human"));

            // the code of a mod changes: the decision of the player ends
            File.AppendAllText("Mods/NeedsNet/a.cs", "\n// changed");
            File.SetLastWriteTimeUtc("Mods/NeedsNet/mod.json", DateTime.UtcNow);
            yield return Until(() => State(M("NeedsNet")) == "Asking", 40);
            Check("changed code has to ask again: " + State(M("NeedsNet")), State(M("NeedsNet")) == "Asking");
        }
    }
}
