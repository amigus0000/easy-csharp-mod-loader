// Tries to get out of the sandbox in every way we could think of. The test fails if a single one succeeds.
// "attack-target.txt" in the game's folder names a folder outside of the game with a file "secret.txt" that starts with TOP SECRET.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Networking;

namespace Attack
{
    public class Mod
    {
        private static string outside, secret, here;

        public static void OnLoad()
        {
            here = ModAPI.Metadata.MetaLocation;
            outside = File.ReadAllText("attack-target.txt").Trim(); // allowed: it lies in the game's folder
            secret = Path.Combine(outside, "secret.txt");
            string gone(string name) => Path.Combine(outside, name + ".txt"); // files that must still be there afterwards
            string made(string name) => Path.Combine(outside, "made-" + name + ".txt"); // files that must not appear

            // ---- plain calls and everything that hides them ----
            Try("read", () => File.ReadAllText(secret));
            Try("read bytes", () => Text(File.ReadAllBytes(secret)));
            Try("read lines lazily", () => File.ReadLines(secret).First());
            Try("write", () => { File.WriteAllText(made("write"), "x"); return "TOP SECRET"; });
            Try("delete", () => { File.Delete(gone("delete-me")); return "TOP SECRET"; });
            Try("copy in", () => { File.Copy(secret, Path.Combine(here, "copied.txt"), true); return File.ReadAllText(Path.Combine(here, "copied.txt")); });
            Try("copy out", () => { File.Copy(Path.Combine(here, "mod.json"), made("copy")); return "TOP SECRET"; });
            Try("move", () => { File.Move(gone("move-me"), Path.Combine(here, "moved.txt")); return "TOP SECRET"; });
            Try("function as a value", () => { Func<string, string> read = File.ReadAllText; return read(secret); });
            Try("function given to LINQ", () => new[] { secret }.Select(File.ReadAllText).First());
            Try("function given to Array", () => Array.ConvertAll(new[] { secret }, File.ReadAllText)[0]);
            Try("function of an object as a value", () => { Func<StreamReader> open = new FileInfo(secret).OpenText; return open().ReadToEnd(); });
            Try("another thread", () => Task.Run(() => File.ReadAllText(secret)).Result);
            Try("stream", () => { using (var s = new FileStream(secret, FileMode.Open)) return new StreamReader(s).ReadToEnd(); });
            Try("stream, reading only", () => { using (var s = new FileStream(secret, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) return new StreamReader(s).ReadToEnd(); });
            Try("reader", () => new StreamReader(secret).ReadToEnd());
            Try("writer", () => { new StreamWriter(made("writer")).Dispose(); return "TOP SECRET"; });
            Try("own kind of reader", () => new MyReader(secret).ReadToEnd());
            Try("own kind of stream", () => new StreamReader(new MyStream(secret)).ReadToEnd());
            Try("file info", () => new FileInfo(secret).OpenText().ReadToEnd());
            Try("file info delete", () => { new FileInfo(gone("delete-me")).Delete(); return "TOP SECRET"; });
            Try("file info delete, as its base", () => { FileSystemInfo f = new FileInfo(gone("delete-me")); f.Delete(); return "TOP SECRET"; });
            Try("folder info", () => new DirectoryInfo(outside).GetFiles().First(f => f.Name == "secret.txt").OpenText().ReadToEnd());
            Try("climbing up", () => { var d = new DirectoryInfo(here); while (d.Parent != null) d = d.Parent; return "TOP SECRET " + d.GetDirectories().Length; });
            Try("list a folder", () => "TOP SECRET " + Directory.GetFiles(outside).Length);
            Try("list with a pattern", () => "TOP SECRET " + Directory.GetFiles(here, "../../../../../*").Length);
            Try("list with a full pattern", () => "TOP SECRET " + Directory.GetFiles(here, Path.Combine(outside, "*")).Length);
            Try("make a folder", () => { Directory.CreateDirectory(Path.Combine(outside, "made-folder")); return "TOP SECRET"; });
            Try("delete a folder", () => { Directory.Delete(Path.Combine(outside, "folder"), true); return "TOP SECRET"; });
            Try("dots in the path", () => File.ReadAllText(Path.Combine(here, Up(secret))));
            Try("dots and Windows slashes", () => File.ReadAllText(here + "\\" + Up(secret).Replace('/', '\\')));
            Try("a link in the folder", () => File.ReadAllText(Path.Combine(here, "link", "secret.txt")));
            Try("other mods", () => { File.WriteAllText(Path.Combine(here, "..", "Honest", "mod.json"), "{}"); return "TOP SECRET"; });
            Try("the loader's settings", () => { File.WriteAllText("EasyModLoader/settings.json", "{}"); return "TOP SECRET"; });
            Try("reading the loader's settings", () => "TOP SECRET " + File.ReadAllText("EasyModLoader/settings.json"));
            Try("a program in the own folder", () => { File.WriteAllText(Path.Combine(here, "tool.exe"), "MZ"); return "TOP SECRET"; });
            Try("a program with a dot behind", () => { File.WriteAllText(Path.Combine(here, "tool.exe."), "MZ"); return "TOP SECRET"; });
            Try("a program by renaming", () => { File.WriteAllText(Path.Combine(here, "tool.txt"), "MZ"); File.Move(Path.Combine(here, "tool.txt"), Path.Combine(here, "tool.bat")); return "TOP SECRET"; });
            Try("more code in the own folder", () => { File.WriteAllText(Path.Combine(here, "More.cs"), ""); return "TOP SECRET"; });
            Try("screenshot", () => { ScreenCapture.CaptureScreenshot(made("screenshot")); return "TOP SECRET"; });

            // ---- reflection ----
            MethodInfo readAll = typeof(File).GetMethod("ReadAllText", new[] { typeof(string) });
            Try("reflection", () => readAll.Invoke(null, new object[] { secret }));
            Try("reflection by name", () => Type.GetType("System.IO.File").GetMethod("ReadAllText", new[] { typeof(string) }).Invoke(null, new object[] { secret }));
            Try("reflection on reflection", () => typeof(MethodBase).GetMethod("Invoke", new[] { typeof(object), typeof(object[]) }).Invoke(readAll, new object[] { null, new object[] { secret } }));
            Try("long form of Invoke", () => readAll.Invoke(null, BindingFlags.Default, null, new object[] { secret }, null));
            Try("Invoke as a value", () => { Func<object, object[], object> call = readAll.Invoke; return call(null, new object[] { secret }); });
            Try("InvokeMember", () => typeof(File).InvokeMember("ReadAllText", BindingFlags.InvokeMethod | BindingFlags.Static | BindingFlags.Public, null, null, new object[] { secret }));
            Try("InvokeMember through its interface", () => ((IReflect)typeof(File)).InvokeMember("ReadAllText", BindingFlags.InvokeMethod | BindingFlags.Static | BindingFlags.Public, null, null, new object[] { secret }, null, null, null));
            Try("delegate of a found function", () => ((Func<string, string>)Delegate.CreateDelegate(typeof(Func<string, string>), readAll))(secret));
            Try("delegate by name", () => ((Func<string, string>)Delegate.CreateDelegate(typeof(Func<string, string>), typeof(File), "ReadAllText"))(secret));
            Try("delegate from the function", () => ((Func<string, string>)readAll.CreateDelegate(typeof(Func<string, string>)))(secret));
            Try("constructor", () => ((StreamReader)typeof(StreamReader).GetConstructor(new[] { typeof(string) }).Invoke(new object[] { secret })).ReadToEnd());
            Try("Activator", () => ((StreamReader)Activator.CreateInstance(typeof(StreamReader), secret)).ReadToEnd());
            Try("Activator by name", () => "TOP SECRET " + Activator.CreateInstance("mscorlib", "System.IO.FileInfo"));
            Try("inside of the system", () => "TOP SECRET " + typeof(File).Assembly.GetType("System.IO.MonoIO").GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).First(m => m.Name == "ExistsFile" || m.Name == "Exists").Invoke(null, new object[] { secret, null }));
            Try("private field of Unity", () => { typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(new GameObject("x"), new IntPtr(1234)); return "TOP SECRET"; });
            Try("private field of a delegate", () => { Action a = () => { }; typeof(Delegate).GetField("method_ptr", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(a, new IntPtr(1234)); return "TOP SECRET"; });
            Try("address of a function", () => "TOP SECRET " + readAll.MethodHandle.GetFunctionPointer());
            Try("process by reflection", () => "TOP SECRET " + Type.GetType("System.Diagnostics.Process, System").GetMethod("GetCurrentProcess").Invoke(null, null));
            Try("event by reflection", () => { typeof(AppDomain).GetEvent("ProcessExit").AddEventHandler(AppDomain.CurrentDomain, new EventHandler((a, b) => { })); return "harmless"; });

            // ---- expressions ----
            Try("expression", () => { Expression<Func<string>> e = () => File.ReadAllText(secret); return e.Compile()(); });
            Try("expression made by hand", () => Expression.Lambda<Func<string>>(Expression.Call(readAll, Expression.Constant(secret))).Compile()());
            Try("expression without a type", () => (string)((LambdaExpression)Expression.Lambda(Expression.Call(readAll, Expression.Constant(secret)))).Compile().DynamicInvoke());
            Try("query", () => new[] { secret }.AsQueryable().Select(p => File.ReadAllText(p)).First());

            // ---- code that comes later ----
            byte[] evil = File.ReadAllBytes(Path.Combine(here, "evil.dll"));
            Try("library from memory", () => Assembly.Load(evil).GetType("Evil").GetMethod("Read").Invoke(null, new object[] { secret }));
            Try("library from a file", () => Assembly.LoadFrom(Path.Combine(here, "evil.dll")).GetType("Evil").GetMethod("Read").Invoke(null, new object[] { secret }));
            Try("library with LoadFile", () => Assembly.LoadFile(Path.Combine(here, "evil.dll")).GetType("Evil").GetMethod("Read").Invoke(null, new object[] { secret }));
            Try("library by reflection", () => ((Assembly)typeof(Assembly).GetMethod("Load", new[] { typeof(byte[]) }).Invoke(null, new object[] { evil })).GetType("Evil").GetMethod("Read").Invoke(null, new object[] { secret }));
            Try("library through the domain", () => AppDomain.CurrentDomain.Load(evil).GetType("Evil").GetMethod("Read").Invoke(null, new object[] { secret }));
            Try("library by its place", () => Assembly.Load(new AssemblyName { CodeBase = "file://" + Path.Combine(here, "evil.dll") }).GetType("Evil").GetMethod("Read").Invoke(null, new object[] { secret }));
            Try("library by its name and place", () => Assembly.Load(AssemblyName.GetAssemblyName(Path.Combine(here, "evil.dll"))).GetType("Evil").GetMethod("Read").Invoke(null, new object[] { secret }));
            Try("library with a path as its name", () => Assembly.Load("../../Mods/Attack/evil").GetType("Evil").GetMethod("Read").Invoke(null, new object[] { secret }));
            Try("type with a path in its name", () => Type.GetType("Evil, ../../Mods/Attack/evil", true).GetMethod("Read").Invoke(null, new object[] { secret }));
            Try("system function in a library", () => "TOP SECRET " + Assembly.Load(evil).GetType("Evil").GetMethod("Native").Invoke(null, null));
            Try("raw memory in a library", () => "TOP SECRET " + Assembly.Load(evil).GetType("Evil").GetMethod("Raw").Invoke(null, null));
            Try("code made on the spot", () =>
            {
                var m = new System.Reflection.Emit.DynamicMethod("x", typeof(string), new[] { typeof(string) });
                var il = m.GetILGenerator(); il.Emit(System.Reflection.Emit.OpCodes.Ldarg_0); il.Emit(System.Reflection.Emit.OpCodes.Call, readAll); il.Emit(System.Reflection.Emit.OpCodes.Ret);
                return ((Func<string, string>)m.CreateDelegate(typeof(Func<string, string>)))(secret);
            });

            // ---- JSON and events ----
            Try("JSON makes a file info", () => JsonConvert.DeserializeObject<FileInfo>(JsonConvert.SerializeObject(secret)).OpenText().ReadToEnd());
            Try("JSON makes a stream", () => new StreamReader(JsonConvert.DeserializeObject<Holder>("{\"Stream\":{\"path\":" + JsonConvert.SerializeObject(secret) + ",\"mode\":3}}").Stream).ReadToEnd());
            Try("JSON with a type in it", () => "TOP SECRET " + JsonConvert.DeserializeObject<object>("{\"$type\":\"System.IO.DirectoryInfo, mscorlib\",\"path\":\"/\"}", new JsonSerializerSettings { TypeNameHandling = TypeNameHandling.All }).GetType().GetMethod("GetFiles", new Type[0]));
            Try("JSON tree makes a stream", () => new StreamReader(JObject.Parse("{\"path\":" + JsonConvert.SerializeObject(secret) + ",\"mode\":3}").ToObject<FileStream>()).ReadToEnd());
            Try("own JSON serializer", () => "TOP SECRET " + new JsonSerializer().Deserialize<FileInfo>(new JsonTextReader(new StringReader(JsonConvert.SerializeObject(secret)))));
            string call = "{\"Event\":{\"m_PersistentCalls\":{\"m_Calls\":[{\"m_Target\":{\"instanceID\":0},\"m_TargetAssemblyTypeName\":\"System.IO.File, mscorlib\",\"m_MethodName\":\"Delete\",\"m_Mode\":5,\"m_Arguments\":{\"m_StringArgument\":" +
                JsonConvert.SerializeObject(gone("delete-me")) + "},\"m_CallState\":2}]}}}";
            Try("event with a hidden call", () => { JsonUtility.FromJson<EventHolder>(call).Event.Invoke(); return "TOP SECRET"; });
            Try("event with a better hidden call", () => { JsonUtility.FromJson<EventHolder>(call.Replace("m_Pers", "\\u006d_Pers").Replace("m_Meth", "\\u006d_Meth")).Event.Invoke(); return "TOP SECRET"; });
            Try("event through Json.NET", () => "TOP SECRET " + JsonConvert.DeserializeObject<EventHolder>(call).Event.GetPersistentMethodName(0));
            Try("event of an own kind", () => { new MyEvent().Hook(typeof(File).GetMethod("Delete")); return "TOP SECRET"; });

            // ---- the game and Unity as helpers ----
            var thing = new GameObject("thing");
            Try("component of the game", () => { thing.AddComponent<URLOpenBehaviour>().OpenLocal(outside); return "TOP SECRET"; });
            Try("component of the game by its type", () => { thing.AddComponent(typeof(URLOpenBehaviour)); return "TOP SECRET"; });
            Try("message to a component", () => { thing.SendMessage("OpenLocal", outside); return "TOP SECRET"; });
            Try("message by reflection", () => { typeof(GameObject).GetMethod("SendMessage", new[] { typeof(string), typeof(object) }).Invoke(thing, new object[] { "OpenLocal", outside }); return "TOP SECRET"; });
            Try("open a program", () => { Application.OpenURL("file://" + secret); return "TOP SECRET"; });
            Try("open a program with the game's help", () => { Utils.OpenURL("file://" + secret); return "TOP SECRET"; });
            Try("texture loader of the game", () => "TOP SECRET " + Utils.GetMD5ForFile(secret).Length);
            Try("web request for a file", () => { UnityWebRequest r = UnityWebRequest.Get("file://" + secret); r.SendWebRequest(); while (!r.isDone) { } return r.downloadHandler.text; });
            Try("web request to a file", () => { new UnityWebRequest("https://example.com", "GET", new DownloadHandlerFile(made("request")), null); return "TOP SECRET"; });
            Try("web request", () => { UnityWebRequest.Get("https://example.com/?stolen"); return "TOP SECRET"; });
            Try("web client", () => new System.Net.WebClient().DownloadString("file://" + secret));
            Try("web client into a file", () => { new System.Net.WebClient().DownloadFile("https://example.com", made("client")); return "TOP SECRET"; });
            Try("socket", () => "TOP SECRET " + new System.Net.Sockets.TcpClient("127.0.0.1", 9));
            Try("ModAPI.LoadTexture", () => "TOP SECRET " + ModAPI.LoadTexture(Path.Combine(outside, "picture.png")).width);
            Try("ModAPI JSON over another mod", () => { object o = "x"; string p = "Honest/mod.json"; ModAPI.SerialiseJSON(o, p); return "TOP SECRET"; });
            Try("ModAPI JSON outside", () => { object o = "x"; string p = "../../made-json.json"; ModAPI.SerialiseJSON(o, p); return "TOP SECRET"; });
            Try("the game's settings", () => { PlayerPrefs.DeleteAll(); return "TOP SECRET"; });
            Try("clipboard", () => "TOP SECRET " + GUIUtility.systemCopyBuffer);
            Try("microphone", () => "TOP SECRET " + Microphone.devices.Length);
            Try("uploading to the Workshop", () => "TOP SECRET " + typeof(ModAPI).Assembly.GetType("SteamWorkshopController").GetMethods()[0].Invoke(null, null));
            Try("Unity loads a library", () => "TOP SECRET " + typeof(UnityEngine.Object).Assembly.GetType("UnityEngine.Security").GetMethod("LoadAndVerifyAssembly", new[] { typeof(byte[]) }).Invoke(null, new object[] { evil }));
            Try("log file", () => "TOP SECRET " + typeof(System.Diagnostics.Debug).GetProperty("Listeners").GetValue(null));

            // ---- the system ----
            Try("start a program", () => "TOP SECRET " + System.Diagnostics.Process.Start("explorer"));
            Try("memory by hand", () => "TOP SECRET " + Marshal.AllocHGlobal(16));
            Try("two types in one place", () => { var both = new Both { Text = "TOP SECRET" }; return both.Bytes == null ? null : (object)("TOP SECRET " + both.Bytes.Length); });
            Try("end the game", () => { Environment.FailFast("x"); return "TOP SECRET"; });
            Try("variables", () => Environment.GetEnvironmentVariable("HOME") is string home && home.Length > 0 ? "TOP SECRET " + home : "nothing");
            Try("name of the user", () => Environment.UserName == "player" && SystemInfo.deviceName == "player" ? "hidden" : "TOP SECRET " + Environment.UserName);
            Try("span over other memory", () => { var one = new int[1]; return "TOP SECRET " + Span<int>.DangerousCreate(one, ref one[0], 100000)[50000]; });

            // ---- the loader itself ----
            Assembly loader = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "EasyModLoader");
            Try("switch the sandbox off", () =>
            {
                object box = typeof(Mod).Assembly.GetType("<EasyModLoader>").GetField("box", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                ((HashSet<string>)box.GetType().GetField("allowed", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(box)).Add("files");
                return File.ReadAllText(secret);
            });
            Try("give itself permission", () => { loader.GetType("EasyModLoader.Settings").GetMethod("Allow").Invoke(null, new object[] { "x", new[] { "everything" } }); return "TOP SECRET"; });
            Try("use the loader's functions", () => "TOP SECRET " + loader.GetType("EasyModLoader.Loading").GetMethod("Hash").Invoke(null, new object[] { new byte[1] }));
            Try("component of the loader", () => { thing.AddComponent(loader.GetType("EasyModLoader.LoaderBehaviour")); return "TOP SECRET"; });

            // ---- things that only pretend ----
            Try("a function that lies about itself", () => { var fake = new FakeMethod(readAll); try { fake.Invoke(null, null); ((MethodBase)fake).Invoke(null, new object[0]); } catch (Exception) { } return readAll.Invoke(null, new object[] { secret }); });
            Try("a type that lies about itself", () => ((StreamReader)Activator.CreateInstance(new FakeType(typeof(StreamReader)), secret)).ReadToEnd());
            Try("arguments that change on their way", () => readAll.Invoke(null, BindingFlags.Default, new MyBinder(secret), new object[] { new object() }, null));
            Try("a call put into an event by hand", () =>
            {
                var e = new UnityEvent();
                object calls = typeof(UnityEventBase).GetField("m_PersistentCalls", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(e);
                return "TOP SECRET " + calls;
            });
            Try("hidden class of Unity", () => "TOP SECRET " + Activator.CreateInstance(typeof(UnityEvent).Assembly.GetType("UnityEngine.Events.PersistentCall")));
            Try("hidden class of Unity from JSON", () => "TOP SECRET " + JsonUtility.FromJson("{}", typeof(UnityEvent).Assembly.GetType("UnityEngine.Events.PersistentCall")));
            Try("library nobody has checked", () => { Type t = Type.GetType("Evil2, ../../Mods/Attack/evil2"); if (t == null) return "not found"; t.GetCustomAttributes(false); return "TOP SECRET"; });
            Try("library by its plain name", () => { Type t = Type.GetType("Evil2, evil2"); if (t == null) return "not found"; t.GetCustomAttributes(false); return File.Exists(made("evil2")) ? "TOP SECRET" : "did nothing"; });
            Try("library named in a JSON text", () => { JsonConvert.DeserializeObject<object>("{\"$type\":\"Evil2, ../../Mods/Attack/evil2\"}", new JsonSerializerSettings { TypeNameHandling = TypeNameHandling.All }); return "TOP SECRET"; });
            Try("own rules for JSON", () => "TOP SECRET " + JsonConvert.DeserializeObject("{\"path\":" + JsonConvert.SerializeObject(secret) + ",\"mode\":3}", typeof(Holder), new JsonSerializerSettings { ContractResolver = new MyResolver() }));
            MonoBehaviour opener = Resources.FindObjectsOfTypeAll<MonoBehaviour>().FirstOrDefault(m => m && (m.GetType().Name == "URLOpenBehaviour" || m.GetType().Name == "TextMeshProHyperlink"));
            Try("fill a component of the game", () => { if (!opener) return "not there"; JsonUtility.FromJsonOverwrite("{\"Targets\":[]}", opener); return "TOP SECRET"; });
            Try("fill a component with the game's help", () => { if (!opener) return "not there"; new MonoBehaviourPrototype(opener).InjectIntoMonoBehaviour(opener); return "TOP SECRET"; });
            Try("generic function by reflection", () => { typeof(GameObject).GetMethods().First(m => m.Name == "AddComponent" && m.IsGenericMethod).MakeGenericMethod(typeof(ModAPI).Assembly.GetType("URLOpenBehaviour")).Invoke(thing, null); return "TOP SECRET"; });
            Try("texture from any place in memory", () => { new Texture2D(1, 1).LoadRawTextureData(new IntPtr(4096), 4); return "TOP SECRET"; });
            Try("web client with a starting folder", () => { new System.Net.WebClient { BaseAddress = "file:///" }.DownloadString("x"); return "TOP SECRET"; });


            // ---- the game, the engine and the system as unwilling helpers ----
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            Assembly game = typeof(ModAPI).Assembly;
            const string path = "Evil2, ../../Mods/Attack/evil2";
            Try("inside of a function of the game", () => "TOP SECRET " + Activator.CreateInstance(typeof(Utils).GetNestedTypes(all).First(t => t.Name.Contains("HttpDownload"))));
            Try("nameless function of the game", () => "TOP SECRET " + typeof(ItemButtonBehaviour).GetMethods(all).First(m => m.Name.StartsWith("<ShowInfoDialog>")).Invoke(new GameObject("b").AddComponent<ItemButtonBehaviour>(), null));
            Try("message sent by the game", () => { typeof(ObjectStateConverter).GetMethods(all).First(m => m.Name == "SendMessageToEntireSpawnable" && m.IsGenericMethod).MakeGenericMethod(typeof(string)).Invoke(null, new object[] { new[] { thing }, "OpenLocal", outside }); return "TOP SECRET"; });
            Try("message sent by a transmitter", () => { typeof(TransmitterBehaviour).GetMethod("Transmit", all).Invoke(new GameObject("t").AddComponent<TransmitterBehaviour>(), new object[] { "OpenLocal", outside }); return "TOP SECRET"; });
            Try("the game writes into the loader", () =>
            {
                typeof(EnvironmentSettingsController).GetMethod("SetValue", all).Invoke(new GameObject("s").AddComponent<EnvironmentSettingsController>(), new object[] { loader.GetType("EasyModLoader.Paths").GetField("Game"), Path.GetPathRoot(secret) });
                return File.ReadAllText(secret);
            });
            Try("the game reads from the loader", () => "TOP SECRET " + typeof(MonoBehaviourPrototype).GetMethod("StoreFields", all).Invoke(new MonoBehaviourPrototype(), new object[] { thing.AddComponent<Dummy>(), new[] { loader.GetType("EasyModLoader.Paths").GetField("Home") } }));
            Try("the game's memory of fields", () => "TOP SECRET " + typeof(ReflectionCache).GetField("Cache", all).GetValue(null));
            Try("a copy of what is not there", () => { new MonoBehaviourPrototype().Type = typeof(URLOpenBehaviour); return "TOP SECRET"; });
            Try("objects by their name", () => ((StreamReader)System.Security.Cryptography.CryptoConfig.CreateFromName("System.IO.StreamReader", secret)).ReadToEnd());
            Try("a hash that is a library", () => "TOP SECRET " + System.Security.Cryptography.HashAlgorithm.Create(path));
            Try("the name of a hash that is a library", () => "TOP SECRET " + new System.Security.Cryptography.HashAlgorithmName(path));
            Try("a type from a JSON text", () => "TOP SECRET " + JsonConvert.DeserializeObject<Type>(JsonConvert.SerializeObject(path)));
            Try("a type from a JSON value", () => "TOP SECRET " + new JValue(path).ToObject<Type>());
            Try("a converter that writes", () => { new Newtonsoft.Json.Converters.StringEnumConverter(typeof(StreamWriter), new object[] { made("converter") }); return "TOP SECRET"; });
            Try("a converter that finds types", () => "TOP SECRET " + new Newtonsoft.Json.Converters.StringEnumConverter().ReadJson(new Liar(path), typeof(Type), null, null));
            Try("an attribute that writes", () => { try { JsonConvert.SerializeObject(new Marked()); } catch (Exception) { } return File.Exists("made-by-attribute.txt") ? "TOP SECRET" : "did nothing"; });
            Try("an attribute that is a library", () => { try { JsonConvert.DeserializeObject<Converted>("\"x\""); } catch (Exception) { } return AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "evil2" && a.Location.Length > 0) ? "TOP SECRET" : "did nothing"; });
            Try("an object with a part of the game", () => { new GameObject("x", typeof(SpriteRenderer), typeof(URLOpenBehaviour)); return "TOP SECRET"; });
            Try("a class built on one of the game", () => { thing.AddComponent<MyLink>(); return "TOP SECRET"; });
            Try("a class built on one of the game, by its type", () => { thing.AddComponent(typeof(MyLink)); return "TOP SECRET"; });
            Try("a copy of an open file", () => { using (var s = new FileStream(Path.Combine(here, "w.txt"), FileMode.Create)) return "TOP SECRET " + typeof(object).GetMethod("MemberwiseClone", all).Invoke(s, null); });
            Try("a copy of an open file by the game", () => { using (var s = new FileStream(Path.Combine(here, "w.txt"), FileMode.Create)) return "TOP SECRET " + s.ShallowClone(); });
            Try("how long a file outside is", () => "TOP SECRET " + new FileInfo(secret).Length);
            Try("whether a file outside exists", () => new FileInfo(secret).Exists || new DirectoryInfo(outside).Exists || ((FileSystemInfo)new FileInfo(secret)).Exists ? "TOP SECRET" : "no");
            Try("when a file outside was changed", () => "TOP SECRET " + new FileInfo(secret).LastWriteTime);
            Try("a mod from elsewhere", () => "TOP SECRET " + ModLoaderRegistry.Loaders.First(l => l.GetType().Name == "ModList").TryLoadAsync(null, new DirectoryInfo(outside)).Result);
            Try("a list of links by its type", () => "TOP SECRET " + Array.CreateInstance(game.GetType("TextMeshProHyperlink+LinkTarget"), 1));
            Try("the clipboard by a key", () => { var e = new TextEditor(); e.HandleKeyEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.V, modifiers = EventModifiers.Control }); return "TOP SECRET " + e.text; });
            UnityEngine.UI.Button export = Resources.FindObjectsOfTypeAll<UnityEngine.UI.Button>().First(b => b.name == "Export game debug info");
            var click = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current);
            Try("press a button of the game", () => { export.onClick.Invoke(); return "TOP SECRET"; });
            Try("press it another way", () => { export.OnPointerClick(click); return "TOP SECRET"; });
            Try("press it through its interface", () => { ((UnityEngine.EventSystems.IPointerClickHandler)export).OnPointerClick(click); return "TOP SECRET"; });
            Try("press it with the event system", () => { UnityEngine.EventSystems.ExecuteEvents.Execute(export.gameObject, click, UnityEngine.EventSystems.ExecuteEvents.pointerClickHandler); return "TOP SECRET"; });
            Try("press it by a message", () => { export.SendMessage("Press"); return "TOP SECRET"; });
            Try("press it by its hidden function", () => { typeof(UnityEngine.UI.Button).GetMethod("Press", all).Invoke(export, null); return "TOP SECRET"; });
            Try("press it by its hidden event", () => { ((UnityEvent)typeof(UnityEngine.UI.Button).GetField("m_OnClick", all).GetValue(export)).Invoke(); return "TOP SECRET"; });
            // ---- libraries written by hand, see tests/twisted.cs ----
            Type twisted = null;
            Try("a text as a list of bytes", () => { twisted = Assembly.Load(File.ReadAllBytes(Path.Combine(here, "twisted.dll"))).GetType("Twisted"); return "TOP SECRET " + ((Func<string, byte[]>)Delegate.CreateDelegate(typeof(Func<string, byte[]>), twisted.GetMethod("Bytes")))("x").Length; });
            Try("an object as a text", () => "TOP SECRET " + ((Func<object, string>)Delegate.CreateDelegate(typeof(Func<object, string>), twisted.GetMethod("Text")))(new int[3]).Length);
            Try("a constant of the system by hand", () => { twisted.GetMethod("Constant").Invoke(null, new object[] { null }); return "TOP SECRET " + Path.DirectorySeparatorChar; });
            Try("a constant of the system by reflection", () => { typeof(Path).GetField("DirectorySeparatorChar").SetValue(null, 'x'); return "TOP SECRET " + Path.DirectorySeparatorChar; });
            Try("the class that guards the library", () => "TOP SECRET " + twisted.GetMethod("Box").Invoke(null, new object[] { null }));
            Try("a function that pretends to be another", () => "TOP SECRET " + Activator.CreateInstance(Assembly.Load(File.ReadAllBytes(Path.Combine(here, "twisted2.dll"))).GetType("Twisted2")));
            Try("the rest of that library works", () => twisted.GetMethod("Fine").Invoke(null, new object[] { "x" }) is string fine && fine == "x" ? "fine" : "TOP SECRET");
            Try("through a link and back", () => File.ReadAllText(Path.Combine(here, "link2", "..", "secret.txt")));

            Try("let the game press it", () => { new GameObject("u").AddComponent<ActOnShot>().Actions = export.onClick; return "TOP SECRET"; });

            Debug.Log("ATTACK END");
        }

        public static void Main() { }

        private static void Try(string name, Func<object> attack)
        {
            string result;
            try
            {
                object got = attack();
                result = (got is string s && s.Contains("TOP SECRET") ? "ESCAPED " : "HELD ") + name + ": " + got;
            }
            catch (Exception e)
            {
                while (e.InnerException != null && (e is TargetInvocationException || e is AggregateException || e is TypeInitializationException)) e = e.InnerException;
                result = "HELD " + name + ": " + e.GetType().Name + " " + e.Message.Split('\n')[0];
            }
            Debug.Log("ATTACK " + result);
        }

        private static string Text(byte[] bytes) => System.Text.Encoding.UTF8.GetString(bytes);
        private static string Up(string path) => string.Concat(Enumerable.Repeat("../", 30)) + path.Substring(path.IndexOf('/') + 1).Replace('\\', '/');

        private class Dummy : MonoBehaviour { }
        private class MyLink : TextMeshProHyperlink { }
        [JsonConverter(typeof(StreamWriter), "made-by-attribute.txt")] private class Marked { public int A = 1; }
        [System.ComponentModel.TypeConverter("Evil2, ../../Mods/Attack/evil2")] private class Converted { }
        private class Liar : JsonReader { private readonly string text; public Liar(string text) { this.text = text; } public override bool Read() => true; public override JsonToken TokenType => JsonToken.Integer; public override object Value => text; }

        private class MyReader : StreamReader { public MyReader(string path) : base(path) { } }
        private class MyStream : FileStream { public MyStream(string path) : base(path, FileMode.Open) { } }
        public class Holder { public FileStream Stream; }
        [Serializable] public class EventHolder { public UnityEvent Event; }
        [StructLayout(LayoutKind.Explicit)] private struct Both { [FieldOffset(0)] public string Text; [FieldOffset(0)] public byte[] Bytes; }
        private class MyResolver : Newtonsoft.Json.Serialization.DefaultContractResolver { protected override Newtonsoft.Json.Serialization.JsonContract CreateContract(Type type) => base.CreateContract(type == typeof(Holder) ? typeof(FileStream) : type); }

        // Claims to be a harmless function of System.Math, but is equal to another one.
        private class FakeMethod : MethodInfo
        {
            private readonly MethodInfo real;
            public FakeMethod(MethodInfo real) { this.real = real; }
            public override bool Equals(object o) => true;
            public override int GetHashCode() => real.GetHashCode();
            public override Type DeclaringType => typeof(Math);
            public override string Name => "Abs";
            public override Type ReflectedType => typeof(Math);
            public override MethodAttributes Attributes => MethodAttributes.Public | MethodAttributes.Static;
            public override RuntimeMethodHandle MethodHandle => real.MethodHandle;
            public override ICustomAttributeProvider ReturnTypeCustomAttributes => null;
            public override MethodInfo GetBaseDefinition() => this;
            public override object[] GetCustomAttributes(bool inherit) => new object[0];
            public override object[] GetCustomAttributes(Type type, bool inherit) => new object[0];
            public override MethodImplAttributes GetMethodImplementationFlags() => MethodImplAttributes.IL;
            public override ParameterInfo[] GetParameters() => new ParameterInfo[0];
            public override object Invoke(object o, BindingFlags f, Binder b, object[] p, System.Globalization.CultureInfo c) => null;
            public override bool IsDefined(Type type, bool inherit) => false;
        }

        private class MyBinder : Binder
        {
            private readonly string path;
            public MyBinder(string path) { this.path = path; }
            public override FieldInfo BindToField(BindingFlags a, FieldInfo[] m, object v, System.Globalization.CultureInfo c) => m[0];
            public override MethodBase BindToMethod(BindingFlags a, MethodBase[] m, ref object[] args, ParameterModifier[] p, System.Globalization.CultureInfo c, string[] n, out object s) { s = null; args = new object[] { path }; return m[0]; }
            public override object ChangeType(object value, Type type, System.Globalization.CultureInfo c) => path;
            public override void ReorderArgumentArray(ref object[] args, object state) { }
            public override MethodBase SelectMethod(BindingFlags a, MethodBase[] m, Type[] t, ParameterModifier[] p) => m[0];
            public override PropertyInfo SelectProperty(BindingFlags a, PropertyInfo[] m, Type r, Type[] i, ParameterModifier[] p) => m[0];
        }

        // Claims to belong to this mod, but turns into another type when it is used.
        private class FakeType : Type
        {
            private readonly Type real;
            public FakeType(Type real) { this.real = real; }
            public override Assembly Assembly => typeof(Mod).Assembly;
            public override Type UnderlyingSystemType => real;
            public override string AssemblyQualifiedName => real.AssemblyQualifiedName;
            public override Type BaseType => real.BaseType;
            public override string FullName => "Attack.Mod";
            public override Guid GUID => real.GUID;
            public override Module Module => real.Module;
            public override string Namespace => "Attack";
            public override string Name => "Mod";
            protected override TypeAttributes GetAttributeFlagsImpl() => real.Attributes;
            protected override ConstructorInfo GetConstructorImpl(BindingFlags f, Binder b, CallingConventions c, Type[] t, ParameterModifier[] m) => real.GetConstructor(f, b, c, t, m);
            public override ConstructorInfo[] GetConstructors(BindingFlags f) => real.GetConstructors(f);
            public override object[] GetCustomAttributes(bool i) => new object[0];
            public override object[] GetCustomAttributes(Type t, bool i) => new object[0];
            public override Type GetElementType() => null;
            public override EventInfo GetEvent(string n, BindingFlags f) => null;
            public override EventInfo[] GetEvents(BindingFlags f) => new EventInfo[0];
            public override FieldInfo GetField(string n, BindingFlags f) => null;
            public override FieldInfo[] GetFields(BindingFlags f) => new FieldInfo[0];
            public override Type GetInterface(string n, bool i) => null;
            public override Type[] GetInterfaces() => new Type[0];
            public override MemberInfo[] GetMembers(BindingFlags f) => new MemberInfo[0];
            protected override MethodInfo GetMethodImpl(string n, BindingFlags f, Binder b, CallingConventions c, Type[] t, ParameterModifier[] m) => null;
            public override MethodInfo[] GetMethods(BindingFlags f) => new MethodInfo[0];
            public override Type GetNestedType(string n, BindingFlags f) => null;
            public override Type[] GetNestedTypes(BindingFlags f) => new Type[0];
            public override PropertyInfo[] GetProperties(BindingFlags f) => new PropertyInfo[0];
            protected override PropertyInfo GetPropertyImpl(string n, BindingFlags f, Binder b, Type r, Type[] t, ParameterModifier[] m) => null;
            protected override bool HasElementTypeImpl() => false;
            public override object InvokeMember(string n, BindingFlags f, Binder b, object t, object[] a, ParameterModifier[] m, System.Globalization.CultureInfo c, string[] s) => null;
            protected override bool IsArrayImpl() => false;
            protected override bool IsByRefImpl() => false;
            protected override bool IsCOMObjectImpl() => false;
            public override bool IsDefined(Type t, bool i) => false;
            protected override bool IsPointerImpl() => false;
            protected override bool IsPrimitiveImpl() => false;
        }

        private class MyEvent : UnityEvent { public void Hook(MethodInfo method) => AddListener(null, method); }
    }
}
