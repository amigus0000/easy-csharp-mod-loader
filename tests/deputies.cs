// The rules of the sandbox say what a mod may call. But the game, the engine and the system are full of functions that do
// things for others: one that sends any message to any object, one that makes an object of any class by its name. A mod may
// not use a helper like that to get what it may not do itself. This program lists them.
//
//   deputies.exe <folder of the built version> <Managed folder of the game>
//
// One line for every function that a mod may call and that leads to something it may not do, either directly or through
// functions the mod cannot reach. deputies.sh compares the list with deputies.txt, where the harmless ones are written down.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using EasyModLoader;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class Program
{
    private static void Main(string[] arguments)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            foreach (string folder in new[] { arguments[0], Path.Combine(arguments[0], "lib") })
            {
                string file = Path.Combine(folder, new AssemblyName(e.Name).Name + ".dll");
                if (File.Exists(file)) return Assembly.LoadFrom(file);
            }
            return null;
        };
        Run(arguments[1]);
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // otherwise Mono.Cecil is looked for before anybody can say where it is
    private static void Run(string managed) => Deputies.List(managed);
}

internal static class Deputies
{
    // Each group is looked at on its own: what happens between functions of one group is followed.
    private static readonly string[][] Groups =
    {
        new[] { "Assembly-CSharp", "Assembly-CSharp-firstpass", "ModModels" }, new[] { "Newtonsoft.Json" }, new[] { "mscorlib" },
        new[] { "System", "System.Core", "System.Numerics", "System.IO.Compression" }, new[] { "UnityEngine*", "Unity.*" }
    };

    // What would be worth the trouble. Everything else that is refused only matters when a mod does it itself.
    private static readonly Regex Worth = new Regex(@"^(System\.IO\.(File|FileStream|Directory|StreamReader|StreamWriter)::(?!GetCurrentDirectory|get_|BeginRead|EndRead|Read$|ReadByte|Seek|Flush|Write$|WriteByte|Close|Dispose)
        |System\.IO\.(FileInfo|DirectoryInfo)::(Create|Delete|Get|Open|Move|Copy)|System\.Diagnostics\.Process(StartInfo)?::|System\.Type::GetType$|System\.Activator::|System\.AppDomain::(Load|Create|Execute)
        |System\.Reflection\.(Assembly::Load|MethodBase::Invoke|ConstructorInfo::Invoke|(Field|Property)Info::[GS]etValue|MethodInfo::CreateDelegate)|System\.Delegate::CreateDelegate|System\.Net\.(Http|Sockets|Web|Dns)
        |Microsoft\.Win32\.Registry|UnityEngine\.Application::OpenURL|UnityEngine\.Networking\.UnityWebRequest::(\.ctor|Get|Post|Put|set_ur)|Steamworks\.(SteamUGC|Ugc\.|SteamFriends::OpenWeb)
        |UnityEngine\.(GameObject|Component)::(SendMessage|BroadcastMessage|AddComponent)|UnityEngine\.ScriptableObject::CreateInstance|UnityEngine\.MonoBehaviour::(Invoke|StartCoroutine))", RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant);

    private static readonly Dictionary<MethodDefinition, HashSet<string>> Direct = new Dictionary<MethodDefinition, HashSet<string>>();
    private static readonly Dictionary<MethodDefinition, HashSet<MethodDefinition>> Calls = new Dictionary<MethodDefinition, HashSet<MethodDefinition>>();

    public static void List(string managed)
    {
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(managed);
        foreach (string[] group in Groups)
        {
            var modules = new HashSet<ModuleDefinition>(group.SelectMany(n => Directory.GetFiles(managed, n + ".dll")).Select(f => ModuleDefinition.ReadModule(f, new ReaderParameters { AssemblyResolver = resolver })));
            MethodDefinition[] all = modules.SelectMany(m => m.GetTypes()).SelectMany(t => t.Methods).Where(m => m.HasBody).ToArray();
            foreach (MethodDefinition method in all) Read(method, modules);
            foreach (MethodDefinition method in Direct.Keys.Where(m => modules.Contains(m.Module) && Judge(m).Verdict == Verdict.Allow).ToArray())
            {
                string own = Plain(method.DeclaringType); // what a class does with its own inside is what it is there for
                string[] ends = Follow(method).Distinct().Where(e => !e.StartsWith(own + "::") && !e.StartsWith(own + "+") && !e.StartsWith("System.IO.Directory::Insecure")).OrderBy(e => e, StringComparer.Ordinal).ToArray();
                if (ends.Length > 0) Console.WriteLine(Name(method) + "(" + string.Join(",", method.Parameters.Select(p => p.ParameterType.Name)) + ") => " + string.Join(", ", ends));
                else if (method.Parameters.Any(p => IsPointer(p.ParameterType)) && UsesReflection(method)) Console.WriteLine(Name(method) + " can be pointed at any function or field");
            }
        }
    }

    private static void Read(MethodDefinition method, HashSet<ModuleDefinition> modules)
    {
        MethodDefinition owner = Owner(method);
        if (!Direct.ContainsKey(owner)) { Direct[owner] = new HashSet<string>(); Calls[owner] = new HashSet<MethodDefinition>(); }
        foreach (Instruction at in method.Body.Instructions)
        {
            if (!(at.Operand is MethodReference called) || !(Resolve(called) is MethodDefinition target)) continue;
            if (modules.Contains(target.Module)) Calls[owner].Add(Owner(target));
            if (Judge(target).Verdict != Verdict.Allow && Worth.IsMatch(Name(target)) && !HasFixedName(at, target)) Direct[owner].Add(Name(target));
        }
    }

    /// <summary>What a function reaches without passing another one that the mod could call itself; those have lines of their own.</summary>
    private static IEnumerable<string> Follow(MethodDefinition start)
    {
        var seen = new HashSet<MethodDefinition> { start };
        var open = new Stack<MethodDefinition>(seen);
        while (open.Count > 0)
        {
            MethodDefinition at = open.Pop();
            if (Direct.TryGetValue(at, out HashSet<string> ends)) foreach (string end in ends) yield return end;
            if (!Calls.TryGetValue(at, out HashSet<MethodDefinition> next)) continue;
            foreach (MethodDefinition called in next) if (!seen.Contains(called) && Judge(called).Verdict != Verdict.Allow) { seen.Add(called); open.Push(called); }
        }
    }

    // ---- the same questions as in src/check/Inspector.cs ----

    private static readonly Dictionary<MethodDefinition, Rule> Known = new Dictionary<MethodDefinition, Rule>();

    private static Rule Judge(MethodDefinition method)
    {
        if (Known.TryGetValue(method, out Rule known)) return known;
        string assembly = method.Module.Assembly.Name.Name;
        TypeDefinition type = method.DeclaringType;
        bool harmless = type.IsEnum || type.BaseType?.FullName == "System.MulticastDelegate" || type.FullName.EndsWith("Exception");
        bool hidden = !(method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly) || !IsVisible(type);
        Rule rule = harmless ? Rule.Free : hidden && Policy.ForHidden(assembly, null).Verdict == Verdict.Ask ? Rule.Ask("code") : Policy.ForMember(assembly, Plain(type), method.Name);
        if (rule.Verdict == Verdict.Allow && !harmless && method.Parameters.Any(p => Policy.IsAddress(p.ParameterType.FullName))) rule = Rule.Ask("native");
        return Known[method] = rule;
    }

    private static bool IsVisible(TypeDefinition type) => type.IsNested ? (type.IsNestedPublic || type.IsNestedFamily || type.IsNestedFamilyOrAssembly) && IsVisible(type.DeclaringType) : type.IsPublic;
    private static string Plain(TypeReference type) => Policy.Plain(type.GetElementType().FullName.Replace('/', '+'));
    private static string Name(MethodReference method) => Plain(method.DeclaringType) + "::" + method.Name;

    private static MethodDefinition Resolve(MethodReference method)
    {
        try { return method.Resolve(); }
        catch (AssemblyResolutionException) { return null; }
    }

    // ---- what the code says ----

    /// <summary>The inside of coroutines and small functions within functions belongs to the function around it.</summary>
    private static MethodDefinition Owner(MethodDefinition method)
    {
        TypeDefinition type = method.DeclaringType;
        string made = method.Name.StartsWith("<") ? method.Name : type.Name;
        if (!made.StartsWith("<") || made.IndexOf('>') < 2) return method;
        string name = made.Substring(1, made.IndexOf('>') - 1);
        while (type.Name.StartsWith("<") && type.DeclaringType != null) type = type.DeclaringType;
        return type.Methods.FirstOrDefault(m => m.Name == name) ?? method;
    }

    private static bool IsPointer(TypeReference type) => type is GenericInstanceType generic ? generic.GenericArguments.Any(IsPointer)
        : type.GetElementType().Namespace == "System.Reflection" && type.Name.Contains("Info");

    private static bool UsesReflection(MethodDefinition method) =>
        method.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>().Any(m => m.DeclaringType.Namespace == "System.Reflection" && Regex.IsMatch(m.Name, "^(GetValue|SetValue|Invoke)"));

    /// <summary>SendMessage("Use") and AddComponent&lt;X&gt;() do always the same; only SendMessage(name) is of use to anybody else.</summary>
    private static bool HasFixedName(Instruction at, MethodDefinition target)
    {
        if (!target.DeclaringType.Namespace.StartsWith("UnityEngine") || target.Name == "OpenURL" || target.DeclaringType.Name == "UnityWebRequest") return false;
        if (at.Operand is GenericInstanceMethod || target.Parameters.Count == 0) return true;
        string first = target.Parameters[0].ParameterType.FullName;
        if (first != "System.String" && first != "System.Type") return true;
        Instruction name = at.Previous; // go back over the arguments behind the name
        for (int left = target.Parameters.Count - 1; name != null && left > 0; name = name.Previous) left += Takes(name) - Gives(name);
        return name != null && (name.OpCode.Code == Code.Ldstr || name.Operand is MethodReference made && made.Name == "GetTypeFromHandle");
    }

    private static int Gives(Instruction at)
    {
        if (at.OpCode.StackBehaviourPush == StackBehaviour.Varpush) return at.Operand is MethodReference called && called.ReturnType.FullName != "System.Void" ? 1 : 0;
        return at.OpCode.StackBehaviourPush == StackBehaviour.Push0 ? 0 : at.OpCode.StackBehaviourPush == StackBehaviour.Push1_push1 ? 2 : 1;
    }

    private static int Takes(Instruction at)
    {
        StackBehaviour behaviour = at.OpCode.StackBehaviourPop;
        if (behaviour == StackBehaviour.Varpop) return at.Operand is MethodReference called ? called.Parameters.Count + (called.HasThis && at.OpCode.Code != Code.Newobj ? 1 : 0) : 0;
        return behaviour == StackBehaviour.Pop0 ? 0 : behaviour.ToString().Split('_').Length;
    }
}
