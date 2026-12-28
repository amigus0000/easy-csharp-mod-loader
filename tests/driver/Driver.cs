// Runs inside of the game next to the loader and plays the player. Writes TEST PASS / TEST FAIL lines into the game's log.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;

namespace TestDriver
{
    public static class Boot
    {
        public static void Init()
        {
            var g = new GameObject("TestDriver");
            UnityEngine.Object.DontDestroyOnLoad(g);
            g.AddComponent<Run>();
        }
    }

    public partial class Run : MonoBehaviour
    {
        private static readonly List<string> Seen = new List<string>();
        private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static void Say(string s) => Debug.Log("TEST " + s);
        private static void Check(string what, bool ok) => Say((ok ? "PASS " : "FAIL ") + what);
        private static Mod M(string name) => ModLoaderRegistry.Mods.FirstOrDefault(m => m.Info.Name == name);
        private static object Inner(Mod m) => m.Loader.GetType().GetMethod("Get", Any).Invoke(m.Loader, new object[] { m });
        private static object Field(object o, string name)
        {
            for (Type t = o.GetType(); t != null; t = t.BaseType) if (t.GetField(name, Any | BindingFlags.DeclaredOnly) is FieldInfo f) return f.GetValue(o);
            throw new MissingFieldException(o.GetType().Name, name);
        }
        private static string State(Mod m) => m == null ? "-" : Field(Inner(m), "State").ToString();
        private static bool Log(string text) { lock (Seen) return Seen.Any(l => l.Contains(text)); }
        private static int Count(string text) { lock (Seen) return Seen.Count(l => l.StartsWith(text)); }
        private static void Decide(Mod m, params string[] allowed) => m.Loader.GetType().GetMethod("Decide", Any).Invoke(m.Loader, new object[] { Inner(m), allowed });

        private void Awake()
        {
            Application.runInBackground = true;
            Application.logMessageReceivedThreaded += (text, _, __) => { if (!text.StartsWith("TEST")) lock (Seen) Seen.Add(text); };
        }

        private void Start() => StartCoroutine(Safe(Go()));

        private IEnumerator Safe(IEnumerator e)
        {
            while (true)
            {
                object c;
                try { if (!e.MoveNext()) break; c = e.Current; }
                catch (Exception x) { Say("FAIL exception " + x); break; }
                yield return c;
            }
            Say("END");
            yield return null;
            System.Diagnostics.Process.GetCurrentProcess().Kill();
        }

        private static IEnumerator Until(Func<bool> done, float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!done() && Time.realtimeSinceStartup < end) yield return null;
        }

        private static IEnumerator LoadMap()
        {
            MapLoaderBehaviour.CurrentMap = MapRegistry.GetAllMaps().First(x => x.name == "Default");
            SceneManager.LoadScene("Main");
            yield return null;
            yield return null;
            yield return Until(() => CatalogBehaviour.Main, 20);
            for (int i = 0; i < 40; i++) yield return null;
        }

        private static GameObject Spawn(string name)
        {
            CatalogBehaviour c = CatalogBehaviour.Main;
            SpawnableAsset a = c.GetSpawnable(name);
            c.SetItem(a);
            int before = CatalogBehaviour.SpawnedGameObjects.Count;
            typeof(CatalogBehaviour).GetMethods(Any).First(m => m.Name == "Spawn" && m.GetParameters()[0].ParameterType == typeof(SpawnableAsset)).Invoke(c, new object[] { a, false });
            return CatalogBehaviour.SpawnedGameObjects.Skip(before).FirstOrDefault();
        }

        private static DialogBox Box(string holding) => FindObjectsOfType<DialogBox>().FirstOrDefault(b => b.Title.Contains(holding));
        private static Button Press(Component root, string label) => root.GetComponentsInChildren<Button>(true).FirstOrDefault(x => x.GetComponentInChildren<TextMeshProUGUI>(true)?.text == label);
    }
}
