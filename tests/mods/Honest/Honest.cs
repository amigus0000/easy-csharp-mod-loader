// Does the things real mods do. None of them may be stopped, and on Linux the paths written for Windows have to work.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Networking;

namespace Honest
{
    public class Mod
    {
        private static MethodInfo libraryMain;

        public static void OnLoad()
        {
            string here = ModAPI.Metadata.MetaLocation;
            Try("read an own file", () => File.ReadAllText(here + "\\sprites\\Text.TXT") == "hello");
            Try("relative path", () => File.ReadAllText("Mods/Honest/Sprites/text.txt") == "hello");
            Try("list own files", () => Directory.GetFiles(here + "\\Runtime", "*.dll").Length == 1);
            Try("write settings", () => { File.WriteAllText(Path.Combine(here, "settings.json"), "{\"a\":1}"); return JsonConvert.DeserializeObject<Dictionary<string, int>>(File.ReadAllText(Path.Combine(here, "settings.json")))["a"] == 1; });
            Try("make and delete a folder", () => { string d = Path.Combine(here, "saves"); Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, "x.txt"), "1"); Directory.Delete(d, true); return !Directory.Exists(d); });
            Try("persistentDataPath", () => { string f = Path.Combine(Application.persistentDataPath, "honest.txt"); File.WriteAllText(f, "x"); return File.Exists(f); });
            Try("AppData", () => { string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Honest"); Directory.CreateDirectory(d); return Directory.Exists(d); });
            Try("temporary file", () => { string f = Path.GetTempFileName(); File.WriteAllText(f, "x"); return File.ReadAllText(f) == "x"; });
            Try("streams", () => { using (var w = new StreamWriter(Path.Combine(here, "w.txt"))) w.Write("abc"); using (var s = new FileStream(Path.Combine(here, "w.txt"), FileMode.Open, FileAccess.Read)) return s.Length == 3; });
            Try("file info", () => new FileInfo(Path.Combine(here, "w.txt")).Length == 3 && new DirectoryInfo(here).GetFiles("*.txt").Length == 1);
            Try("a file that is not there", () => !File.Exists(Path.Combine(here, "nothing.txt")) && !File.Exists("/nothing/here.txt"));
            Try("game files can be read", () => File.Exists("steam_appid.txt") && File.ReadAllText("steam_appid.txt").StartsWith("1118200"));
            Try("ModAPI JSON", () => { object o = new Dictionary<string, int> { { "b", 2 } }; string p = "Honest/own.json"; ModAPI.SerialiseJSON(o, p); return ModAPI.DeserialiseJSON<Dictionary<string, int>>(p)["b"] == 2; });
            Try("sprite with the wrong case", () => ModAPI.LoadSprite("Sprites\\BRICK.png").texture.width == 28);
            Try("texture by its full path", () => Utils.LoadTexture(here + "/sprites/brick.PNG", FilterMode.Point, false).width == 28);
            Try("private field of the game", () => typeof(ModAPI).GetField("metadata", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null) == ModAPI.Metadata);
            Try("private function of the game", () => typeof(ModLoader).GetMethod("AlphaNumeric", BindingFlags.Static | BindingFlags.NonPublic) != null);
            Try("own things by reflection", () => (int)typeof(Mod).GetMethod("Secret", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { 20 }) == 21 && (string)Type.GetType("Honest.Parts").GetField("Text").GetValue(null) == "parts");
            Try("delegates by reflection", () => ((Func<int, int>)Delegate.CreateDelegate(typeof(Func<int, int>), typeof(Mod).GetMethod("Secret", BindingFlags.Static | BindingFlags.NonPublic)))(1) == 2);
            Try("make objects by their type", () => Activator.CreateInstance(typeof(List<int>)) is List<int> && Activator.CreateInstance<Parts>() != null && Make<Parts>() != null);
            Try("expression", () => NameOf(() => Parts.Text) == "Text" && Compiled<int>(() => 40 + 2) == 42);
            Try("own data as JSON", () => JsonConvert.DeserializeObject<Save>(JsonConvert.SerializeObject(new Save { Where = new Vector2(1, 2), Names = { "a" } })).Names[0] == "a" && JsonUtility.FromJson<Save>("{\"Number\":7}").Number == 7);
            Try("library the usual way", () =>
            {
                // how the most popular mods start: everything by reflection
                Type file = Type.GetType("System.IO.File"), assembly = Type.GetType("System.Reflection.Assembly"), folder = Type.GetType("System.IO.Directory, mscorlib");
                var files = (string[])folder.GetMethod("GetFiles", new[] { typeof(string) }).Invoke(null, new object[] { ModAPI.Metadata.MetaLocation + "\\Runtime" });
                var bytes = (byte[])file.GetMethod("ReadAllBytes").Invoke(null, new object[] { files[0] });
                var loaded = (Assembly)assembly.GetMethods().First(m => m.Name == "Load" && m.GetParameters()[0].ParameterType.Name == "Byte[]" && m.GetParameters().Length == 1).Invoke(null, new object[] { bytes });
                libraryMain = loaded.GetType("Library.Mod").GetMethod("Main");
                return (string)loaded.GetType("Library.Mod").GetMethod("Hello").Invoke(null, new object[] { here }) == "hello from the library";
            });
            Try("asset bundle by reflection", () =>
            {
                // the file is no bundle, so Unity gives back nothing; what counts is that the call arrives
                Type bundle = Type.GetType("UnityEngine.AssetBundle, UnityEngine.AssetBundleModule");
                return bundle.GetMethod("LoadFromFile", new[] { typeof(string) }).Invoke(null, new object[] { here + "\\sprites\\TEXT.txt" }) == null && bundle.GetMethod("LoadAsset", new[] { typeof(string), typeof(Type) }) != null;
            });
            Try("settings of the player", () => { PlayerPrefs.SetInt("honest", 3); int n = PlayerPrefs.GetInt("honest", 0); PlayerPrefs.DeleteKey("honest"); return n == 3; });
            Try("hidden state of the game", () =>
            {
                FieldInfo field = typeof(UserPreferenceManager).GetField("Current", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                object current = field.GetValue(null);
                field.SetValue(null, current);
                return current != null;
            });
            Try("properties by reflection", () =>
            {
                var g = new GameObject("p");
                PropertyInfo layer = typeof(GameObject).GetProperty("layer");
                layer.SetValue(g, 5);
                bool ok = (int)layer.GetValue(g) == 5 && (int)layer.GetValue(g, null) == 5;
                UnityEngine.Object.Destroy(g);
                return ok;
            });
            Try("events by reflection", () => { Listener.Rang = 0; var l = new Listener.Bell(); l.GetType().GetEvent("Ring").AddEventHandler(l, new Action(() => Listener.Rang++)); l.Go(); return Listener.Rang == 1; });
            Try("out arguments by reflection", () => { var a = new object[] { "12", 0 }; return (bool)typeof(int).GetMethod("TryParse", new[] { typeof(string), typeof(int).MakeByRefType() }).Invoke(null, a) && (int)a[1] == 12; });
            Try("web client only named", () => typeof(System.Net.WebUtility).Name == "WebUtility" && System.Net.WebUtility.UrlEncode("a b") == "a+b");
            Try("messages", () => { var g = new GameObject("m"); g.AddComponent<Listener>(); g.SendMessage("Hear", 5); bool ok = Listener.Heard == 5; UnityEngine.Object.Destroy(g); return ok; });
            Try("events", () => { int n = 0; var e = new UnityEngine.Events.UnityEvent(); e.AddListener(() => n++); e.Invoke(); return n == 1; });
            Try("other assemblies", () => AppDomain.CurrentDomain.GetAssemblies().SelectMany(a => { try { return a.GetTypes(); } catch (ReflectionTypeLoadException) { return new Type[0]; } }).Any(t => t.Name == "PhysicalBehaviour"));
            Try("hash", () => { using (var md5 = System.Security.Cryptography.MD5.Create()) return md5.ComputeHash(new byte[1]).Length == 16; });
            Try("copies", () => new Parts2 { A = 5 }.Copy().A == 5 && ModAPI.FindPhysicalProperties("Metal").ShallowClone());
            Try("object with its parts", () => { var g = new GameObject("o", typeof(SpriteRenderer), typeof(Listener)); bool ok = g.GetComponent<Listener>() && g.GetComponent<SpriteRenderer>(); UnityEngine.Object.Destroy(g); return ok; });
            Try("an own button", () => { int n = 0; var g = new GameObject("b", typeof(UnityEngine.UI.Button)); var b = g.GetComponent<UnityEngine.UI.Button>(); b.onClick.AddListener(() => n++); b.onClick.Invoke(); b.OnPointerClick(new UnityEngine.EventSystems.PointerEventData(null)); UnityEngine.Object.Destroy(g); return n >= 1; });
            Try("an event that raises another", () => { int n = 0; var one = new UnityEngine.Events.UnityEvent(); var two = new UnityEngine.Events.UnityEvent(); two.AddListener(() => n++); one.AddListener(two.Invoke); one.Invoke(); return n == 1; });
            Try("an event with a value", () => { float got = 0; var e = new FloatEvent(); e.AddListener(v => got = v); e.Invoke(2f); return got == 2f; });
            Try("names in JSON", () => JsonConvert.SerializeObject(new Named { Kind = Kind.Second }) == "{\"kind\":\"Second\"}" && JsonConvert.DeserializeObject<Named>("{\"kind\":\"Second\"}").Kind == Kind.Second);
            Try("an own JSON converter", () => JsonConvert.DeserializeObject<Boxed>("7").Value == 7);
            Try("facts about own files", () => new FileInfo(here + "/Honest.cs").Exists && new FileInfo(Path.Combine(here, "Honest.cs")).LastWriteTime.Year > 2000 && !new FileInfo(Path.Combine(here, "nothing")).Exists && new DirectoryInfo(here).Exists);
            Try("hash by its name", () => System.Security.Cryptography.HashAlgorithm.Create("SHA256") != null && System.Security.Cryptography.SHA256.Create().ComputeHash(new byte[1]).Length == 32);
            Try("a font of the system", () => new Font("Arial"));
            Try("sound from a file", () => { UnityWebRequest r = UnityWebRequestMultimedia.GetAudioClip("file://" + here + "/Sprites/text.txt", AudioType.WAV); return r.url.StartsWith("file://"); });
            new GameObject("Honest").AddComponent<Runner>();
            Debug.Log("HONEST END");
        }

        public static void Main()
        {
            ModAPI.Register(new Modification
            {
                OriginalItem = ModAPI.FindSpawnable("Brick"), NameOverride = "Honest Brick", DescriptionOverride = "d", CategoryOverride = ModAPI.FindCategory("Misc."), ThumbnailOverride = ModAPI.LoadSprite("sprites\\brick.png"),
                AfterSpawn = g => { g.GetComponent<SpriteRenderer>().sprite = ModAPI.LoadSprite("sprites/Brick.png"); g.AddComponent<Spin>(); Debug.Log("HONEST spawned"); }
            });
            libraryMain?.Invoke(null, null);
        }

        private static int Secret(int x) => x + 1;
        private static T Make<T>() where T : new() => new T();
        private static string NameOf<T>(Expression<Func<T>> e) => ((MemberExpression)e.Body).Member.Name;
        private static T Compiled<T>(Expression<Func<T>> e) => e.Compile()();

        private static void Try(string name, Func<bool> test)
        {
            string result;
            try { result = test() ? "WORKS " + name : "WRONG " + name; }
            catch (Exception e) { result = "WRONG " + name + ": " + (e.InnerException ?? e).GetType().Name + " " + (e.InnerException ?? e).Message; }
            Debug.Log("HONEST " + result);
        }
    }

    public class Parts2 { public int A; public Parts2 Copy() => (Parts2)MemberwiseClone(); }
    [Serializable] public class FloatEvent : UnityEngine.Events.UnityEvent<float> { }
    public enum Kind { First, Second }
    public class Named { [JsonProperty("kind"), JsonConverter(typeof(Newtonsoft.Json.Converters.StringEnumConverter))] public Kind Kind; [JsonIgnore] public int Hidden = 3; }
    [JsonConverter(typeof(BoxedConverter))] public class Boxed { public int Value; }
    public class BoxedConverter : JsonConverter
    {
        public override bool CanConvert(Type type) => type == typeof(Boxed);
        public override object ReadJson(JsonReader reader, Type type, object existing, JsonSerializer serializer) => new Boxed { Value = serializer.Deserialize<int>(reader) };
        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer) => writer.WriteValue(((Boxed)value).Value);
    }
    [Serializable] public class Save { public int Number; public Vector2 Where; public List<string> Names = new List<string>(); }
    public class Listener : MonoBehaviour { public class Bell { public event Action Ring; public void Go() => Ring?.Invoke(); } public static int Heard, Rang; private void Hear(int x) => Heard = x; }
    public class Spin : MonoBehaviour { }
    public class Runner : MonoBehaviour
    {
        private IEnumerator Start()
        {
            UnityWebRequest r = UnityWebRequest.Get("file://" + Path.GetFullPath("Mods/Honest/Sprites/text.txt"));
            yield return r.SendWebRequest();
            Debug.Log("HONEST " + (r.downloadHandler.text == "hello" ? "WORKS" : "WRONG") + " file by web request " + r.error);
        }
    }
}
