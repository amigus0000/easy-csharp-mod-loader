using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.Events;
using Object = UnityEngine.Object;

namespace EasyModLoader
{
    /// <summary>
    /// The filters and replacements that policy.txt names. The rewritten code of a mod calls them directly; what a mod
    /// reaches by reflection gets here through GuardReflection.cs. Public only because mods have to be able to call them:
    /// a mod that tries to use this class on its own is refused before it starts.
    /// </summary>
    public static partial class Guard
    {
        // ---- filters: they take a value and give back the one to use, or end the call ----

        public static string Read(string path, Sandbox box) => box.Reach(path, false, "read");
        public static string Write(string path, Sandbox box) => box.Reach(path, true, "change");
        public static string AnyPath(string path, Sandbox box) => string.IsNullOrEmpty(path) ? path : box.Repair(path);

        /// <summary>Outside of the allowed folders nothing exists, as far as the mod can tell.</summary>
        public static string Exists(string path, Sandbox box)
        {
            if (string.IsNullOrEmpty(path)) return path;
            try
            {
                string found = box.Repair(path);
                return !box.MayRead(Path.GetFullPath(found)) ? Path.Combine(box.Private, "\u2205") : found.Contains("..") ? Path.GetFullPath(found) : found;
            }
            catch (Exception) { return path; } // not a path at all, so File.Exists says false
        }

        /// <summary>Paths of ModAPI are relative to the folder of the mod.</summary>
        public static string Asset(string path, Sandbox box)
        {
            if (string.IsNullOrEmpty(path)) return path;
            string repaired = Platform.Windows ? path : path.Replace('\\', '/');
            return box.Reach(Path.Combine(box.Folder, repaired), false, "read");
        }

        /// <summary>What to look for in a folder must not lead out of it.</summary>
        public static string Pattern(string pattern, Sandbox box)
        {
            if (pattern == null) return null;
            if (!Platform.Windows) pattern = pattern.Replace('\\', '/');
            if (pattern.Split('/', '\\').Contains("..") || Path.IsPathRooted(pattern) || pattern.IndexOf(':') >= 0) throw box.Refuse("files", "look outside of a folder: " + pattern);
            return pattern;
        }

        public static string Open(string path, FileMode mode, FileAccess access, Sandbox box) =>
            box.Reach(path, mode != FileMode.Open || access != FileAccess.Read, mode == FileMode.Open && access == FileAccess.Read ? "read" : "change");

        public static T ReadInfo<T>(T info, Sandbox box) where T : FileSystemInfo
        {
            if (info != null && !box.MayRead(info.FullName)) throw box.Refuse("files", "read " + info.FullName);
            return info;
        }

        public static T WriteInfo<T>(T info, Sandbox box) where T : FileSystemInfo
        {
            if (info != null) box.Reach(info.FullName, true, "change");
            return info;
        }

        public static FileInfo OpenInfo(FileInfo info, FileMode mode, FileAccess access, Sandbox box)
        {
            if (info != null) Open(info.FullName, mode, access, box);
            return info;
        }

        /// <summary>Files are looked at like any other file; everything else is the internet.</summary>
        public static string Url(string url, Sandbox box)
        {
            if (string.IsNullOrWhiteSpace(url)) return url;
            string text = url.Trim();
            if (text.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return FileUrl(box.Reach(FromFileUrl(text), false, "read"));
            int colon = text.IndexOf(':');
            if (colon == 1 || colon < 0 && (text[0] == '/' || text[0] == '\\' || File.Exists(box.Repair(text)))) return box.Reach(text, false, "read"); // C:\x.mp3, /x.mp3
            box.Demand("internet", Uri.TryCreate(text, UriKind.Absolute, out Uri uri) && uri.Host.Length > 0 ? uri.Host : text);
            return url;
        }

        public static Uri UrlOf(Uri uri, Sandbox box)
        {
            if (uri == null) return null;
            string text = uri.IsAbsoluteUri ? uri.AbsoluteUri : uri.OriginalString, checkedUrl = Url(text, box);
            return checkedUrl == text ? uri : new Uri(checkedUrl, UriKind.RelativeOrAbsolute);
        }

        private static string FromFileUrl(string url)
        {
            string path = Uri.UnescapeDataString(url.Substring(5)).Replace('\\', '/');
            string bare = path.TrimStart('/');
            if (path.Length - bare.Length == 2 && !(bare.Length > 1 && bare[1] == ':')) return "//" + bare; // file://server/share is another computer
            return bare.Length > 1 && bare[1] == ':' ? bare : path.Length > bare.Length ? "/" + bare : bare;
        }

        private static string FileUrl(string path)
        {
            string full = Path.GetFullPath(path).Replace('\\', '/');
            return "file://" + (full[0] == '/' ? "" : "/") + string.Join("/", full.Split('/').Select((p, i) => i == 0 && p.Length == 2 && p[1] == ':' ? p : Uri.EscapeDataString(p)));
        }

        /// <summary>Code that a mod loads while it runs is checked and rewritten like the mod itself.</summary>
        public static byte[] Code(byte[] image, Sandbox box) => image == null ? null : Loading.Check(image, box);
        public static string CodeFile(string path, Sandbox box) => Loading.CheckFile(Read(path, box), box);
        /// <summary>A library asked for by its name: only the name counts, never a path that hides in it.</summary>
        public static string CodeName(string name, Sandbox box)
        {
            if (name != null && (name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || name.Contains(".."))) throw box.Refuse("code", "load " + name);
            return name;
        }

        public static AssemblyName CodeNameOf(AssemblyName name, Sandbox box)
        {
            if (name == null) return null;
            CodeName(name.FullName, box);
            if (!string.IsNullOrEmpty(name.CodeBase)) Loading.Load(File.ReadAllBytes(Read(FromFileUrl(name.CodeBase.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ? name.CodeBase : "file:" + name.CodeBase), box)), box);
            return new AssemblyName(name.FullName); // found among the libraries that are loaded by now
        }

        public static T Nothing<T>(T value, Sandbox box) where T : class => null;

        /// <summary>Unity's JSON reader can fill in the calls an event makes, and those can be any function of the system.</summary>
        public static string Json(string json, Sandbox box)
        {
            if (json == null) return null;
            string text = json.IndexOf("\\u", StringComparison.Ordinal) < 0 ? json
                : System.Text.RegularExpressions.Regex.Replace(json, "\\\\u([0-9a-fA-F]{4})", m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
            if (text.Contains("m_PersistentCalls") || text.Contains("m_MethodName")) throw box.Refuse("code", "hide a call in a JSON text");
            return json;
        }

        /// <summary>Unity calls a function by its name on all components of an object, also on those of the game.</summary>
        public static string Message(string name, Sandbox box)
        {
            if (name != null && Messages.Value.TryGetValue(name, out string kind)) box.Demand(kind, "call " + name + " of the game");
            return name;
        }

        private static readonly Lazy<Dictionary<string, string>> Messages = new Lazy<Dictionary<string, string>>(() =>
        {
            var names = new Dictionary<string, string> { { "OnPointerClick", "code" }, { "OnSubmit", "code" }, { "Press", "code" } };
            var usual = new HashSet<string> { "Awake", "Start", "Update", "FixedUpdate", "LateUpdate", "OnEnable", "OnDisable", "OnDestroy", "OnGUI", "OnPointerEnter", "OnPointerExit" };
            foreach (Type type in typeof(ModAPI).Assembly.GetTypes().Where(t => typeof(MonoBehaviour).IsAssignableFrom(t)))
            foreach (MethodInfo method in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                Rule rule = Policy.For(method);
                if (rule.Verdict == Verdict.Ask && !usual.Contains(method.Name) && method.Name.IndexOf('_') < 0) names[method.Name] = rule.Kind;
            }
            return names;
        });

        /// <summary>A type of which an object is about to be made.</summary>
        public static Type TypeOf(Type type, Sandbox box)
        {
            if (type == null || type == typeof(string)) return type;
            // Json.NET would look a type up by its name, and that may hold the path of any library.
            if (typeof(Type).IsAssignableFrom(type)) box.Demand("code", "make a type from its name");
            Rule rule = RuleOfClass(type, out bool own);
            if (!own && rule.Verdict == Verdict.Allow && !type.IsEnum && !type.IsPrimitive)
                rule = type.GetConstructors(BindingFlags.Instance | BindingFlags.Public).Select(Policy.For).FirstOrDefault(r => r.Verdict != Verdict.Allow) ?? rule;
            if (rule.Verdict != Verdict.Allow) box.Demand(rule.Kind, "make a " + type.FullName);
            return type;
        }

        /// <summary>A copy, so that the mod cannot exchange one after it has been looked at.</summary>
        public static Type[] TypesOf(Type[] types, Sandbox box) => types?.Select(t => TypeOf(t, box)).ToArray();

        /// <summary>A class that the mod has written itself counts like the class of the game or the system it is built on.</summary>
        private static Rule RuleOfClass(Type type, out bool own)
        {
            own = false;
            while (type != null && Policy.IsReal(type) && Sandbox.IsMod(type.Assembly)) { own = true; type = type.BaseType; }
            return type == null ? Rule.Free : Policy.For(type);
        }

        /// <summary>An object that a function of Unity or the game is about to fill with data. Not every component of the game is meant for that.</summary>
        public static T Target<T>(T target, Sandbox box)
        {
            if (target == null) return target;
            Rule rule = RuleOfClass(target.GetType(), out _);
            if (rule.Verdict != Verdict.Allow) box.Demand(rule.Kind, "change a " + target.GetType().FullName);
            return target;
        }

        /// <summary>
        /// A plain copy shares its inside with the original. For an open file that would be fatal, so only things of the mods and
        /// of the game may be copied this way.
        /// </summary>
        public static T Own<T>(T target, Sandbox box) where T : class
        {
            Assembly from = target?.GetType().Assembly;
            if (from != null && !Sandbox.IsMod(from) && from != typeof(ModAPI).Assembly && !(target is Object)) box.Demand("code", "copy a " + target.GetType().FullName);
            return target;
        }

        /// <summary>Pressing a button is the same as calling what hangs on it.</summary>
        public static T Press<T>(T pressed, Sandbox box) where T : class
        {
            Rule rule = pressed is UnityEventBase raised ? Events.Behind(raised) : pressed is Component part ? Events.Behind(part) : null;
            if (rule != null) box.Demand(rule.Kind, "press a button of the game");
            return pressed;
        }

        /// <summary>A function that will be called later without coming past here again.</summary>
        public static MethodInfo Method(MethodInfo method, Sandbox box)
        {
            if (method == null) return null;
            Rule rule = RuleOf(method);
            if (rule.Verdict != Verdict.Allow) box.Demand(rule.Kind, Name(method));
            return method;
        }

        public static T Made<T>(T made, Sandbox box) where T : Delegate
        {
            if (made != null) foreach (Delegate one in made.GetInvocationList()) Method(one.Method, box);
            return made;
        }

        public static T Tree<T>(T expression, Sandbox box) where T : LambdaExpression
        {
            if (expression != null) new TreeReader(box).Visit(expression);
            return expression;
        }

        private sealed class TreeReader : ExpressionVisitor
        {
            private readonly Sandbox box;
            public TreeReader(Sandbox box) { this.box = box; }
            private void Look(MemberInfo member)
            {
                if (member == null) return;
                Rule rule = RuleOf(member);
                if (rule.Verdict != Verdict.Allow) box.Demand(rule.Kind, Name(member));
            }
            private void LookAtProperty(MemberInfo member)
            {
                if (member is PropertyInfo property) { Look(property.GetGetMethod(true)); Look(property.GetSetMethod(true)); }
                else Look(member);
            }
            protected override Expression VisitMethodCall(MethodCallExpression node) { Look(node.Method); return base.VisitMethodCall(node); }
            protected override Expression VisitNew(NewExpression node) { Look(node.Constructor); return base.VisitNew(node); }
            protected override Expression VisitMember(MemberExpression node) { LookAtProperty(node.Member); return base.VisitMember(node); }
            protected override Expression VisitUnary(UnaryExpression node) { Look(node.Method); return base.VisitUnary(node); }
            protected override Expression VisitBinary(BinaryExpression node) { Look(node.Method); return base.VisitBinary(node); }
            protected override Expression VisitIndex(IndexExpression node) { LookAtProperty(node.Indexer); return base.VisitIndex(node); }
            protected override ElementInit VisitElementInit(ElementInit node) { Look(node.AddMethod); return base.VisitElementInit(node); }
            protected override MemberBinding VisitMemberBinding(MemberBinding node) { LookAtProperty(node.Member); return base.VisitMemberBinding(node); }
            protected override Expression VisitSwitch(SwitchExpression node) { Look(node.Comparison); return base.VisitSwitch(node); }
            protected override Expression VisitExtension(Expression node) { box.Demand("code", "an unknown kind of expression"); return base.VisitExtension(node); }
            protected override Expression VisitDynamic(DynamicExpression node) { box.Demand("code", "a dynamic expression"); return base.VisitDynamic(node); }
        }

        /// <summary>Objects from an asset bundle may carry events that call any function of the system. Those calls are switched off.</summary>
        public static T Clean<T>(T loaded, Sandbox box)
        {
            Events.Clean(loaded, box);
            return loaded;
        }

        // ---- replacements: outside of the allowed folders nothing exists ----

        public static bool IsThere(FileSystemInfo info, Sandbox box) => box.MayRead(info.FullName) && info.Exists;
        public static bool IsThere(FileInfo info, Sandbox box) => box.MayRead(info.FullName) && info.Exists;
        public static bool IsThere(DirectoryInfo info, Sandbox box) => box.MayRead(info.FullName) && info.Exists;

        // ---- replacements: names as the mod knows them ----

        public static AssemblyName PlainName(Assembly assembly, Sandbox box)
        {
            AssemblyName name = assembly.GetName();
            name.Name = Loading.PlainName(name.Name);
            return name;
        }

        public static AssemblyName PlainName(Assembly assembly, bool copied, Sandbox box) => PlainName(assembly, box);
        public static string PlainFullName(Assembly assembly, Sandbox box) => Loading.PlainName(assembly.FullName);

        // ---- replacements: private folders instead of the user's own ----

        public static string Nobody(Sandbox box) => "player";
        public static string NoVariable(string name, Sandbox box) => null;
        public static string NoVariable(string name, EnvironmentVariableTarget target, Sandbox box) => null;
        public static string PrivateData(Sandbox box) => box.PrivateFolder(null);
        public static string PrivateTemp(Sandbox box) => box.PrivateFolder("temp") + Path.DirectorySeparatorChar;
        public static string PrivateTempFile(Sandbox box) => Path.Combine(box.PrivateFolder("temp"), Path.GetRandomFileName() + ".tmp");
        public static string PrivateFolder(Environment.SpecialFolder folder, Sandbox box) => box.PrivateFolder(folder.ToString());
        public static string PrivateFolder(Environment.SpecialFolder folder, Environment.SpecialFolderOption option, Sandbox box) => box.PrivateFolder(folder.ToString());

        // ---- replacements: things the player decides ----

        /// <summary>Set by the interface: asks the player whether to open the page.</summary>
        public static Action<Sandbox, string> AskToOpen;

        public static void OpenLink(string url, Sandbox box)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            bool page = Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri uri) && (uri.Scheme == "https" || uri.Scheme == "http");
            if (!page) throw box.Refuse("programs", "open " + url); // file:, steam: and others start programs
            AskToOpen?.Invoke(box, uri.AbsoluteUri);
        }

        public static void PickFile(FilePicker.Filter[] filters, bool several, Action<string[]> then, Sandbox box) => FilePicker.OpenFile(filters, several, files =>
        {
            if (files != null) box.Pick(files.Where(f => !string.IsNullOrWhiteSpace(f)));
            then?.Invoke(files);
        });

        // ---- replacements: the game's own JSON files, which lie in Mods/ ----

        private static string JsonPath(string path, bool write, Sandbox box)
        {
            if (path == null || !path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("path argument has to end with .json");
            string relative = Platform.Windows ? path : path.Replace('\\', '/'), full = Path.GetFullPath(Path.Combine(Paths.Mods, relative));
            if (box.MayWrite(full)) return full;
            // Mods/settings.json and Mods/Something/settings.json, unless that folder is another mod
            string folder = Path.GetDirectoryName(full);
            bool own = full.StartsWith(Paths.Mods + Path.DirectorySeparatorChar) && box.MayRead(full) && !Path.GetFileName(full).Equals("mod.json", StringComparison.OrdinalIgnoreCase);
            for (; own && folder.Length > Paths.Mods.Length; folder = Path.GetDirectoryName(folder)) own = !File.Exists(Path.Combine(folder, "mod.json"));
            if (own || !write && box.MayRead(full)) return full;
            throw box.Refuse("files", (write ? "change " : "read ") + full);
        }

        public static void SaveJson(in object value, in string path, Sandbox box)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            File.WriteAllText(JsonPath(path, true, box), Newtonsoft.Json.JsonConvert.SerializeObject(value, GameJson.Value));
        }

        private static readonly Lazy<Newtonsoft.Json.JsonSerializerSettings> GameJson = new Lazy<Newtonsoft.Json.JsonSerializerSettings>(() =>
            (Newtonsoft.Json.JsonSerializerSettings)typeof(ModAPI).GetField("modJsonSerializerSettings", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(null)
            ?? new Newtonsoft.Json.JsonSerializerSettings { Formatting = Newtonsoft.Json.Formatting.Indented });

        public static T LoadJson<T>(in string path, Sandbox box) => JsonDeserialize<T>(File.ReadAllText(JsonPath(path, false, box)), box);
        public static void DeleteJson(in string path, Sandbox box) => File.Delete(JsonPath(path, true, box));
    }
}
