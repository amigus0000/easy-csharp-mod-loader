using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace EasyModLoader
{
    public enum Verdict { Allow, Ask, Check, Swap }

    /// <summary>What policy.txt says about one function.</summary>
    public sealed class Rule
    {
        public const int This = -1, Result = -2;

        public Verdict Verdict;
        public string Kind;                       // what the player would have to allow; see Permissions.cs
        public Dictionary<int, string> Filters;   // argument number, This or Result -> name of the filter
        public string Function;                   // what runs instead
        public bool ReadOnly;                     // a field: allowed, but not to be changed

        public static readonly Rule Free = new Rule { Verdict = Verdict.Allow };
        public static Rule Ask(string kind) => new Rule { Verdict = Verdict.Ask, Kind = kind };
    }

    /// <summary>
    /// Reads policy.txt and answers questions about it. Used twice: when the finished code of a mod is inspected and
    /// rewritten, and again while the mod runs, for everything it reaches by reflection.
    /// </summary>
    public static class Policy
    {
        private sealed class MemberRule { public string[] Names; public Rule Rule; }

        private static readonly Dictionary<string, List<MemberRule>> Members = new Dictionary<string, List<MemberRule>>();
        private static readonly Dictionary<string, Rule> Types = new Dictionary<string, Rule>(), Spaces = new Dictionary<string, Rule>(), Trees = new Dictionary<string, Rule>();
        private static readonly Rule Unknown = Rule.Ask("unusual");
        private static readonly HashSet<string> Game = new HashSet<string> { "Assembly-CSharp", "Assembly-CSharp-firstpass" };

        static Policy()
        {
            using (Stream file = typeof(Policy).Assembly.GetManifestResourceStream("policy.txt"))
            using (var reader = new StreamReader(file))
                for (string line; (line = reader.ReadLine()) != null;) Read(line);
        }

        // ---- reading ----

        private static void Read(string line)
        {
            string[] words = line.Split('#')[0].Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return;
            switch (words[0])
            {
                case "allow":
                    foreach (string what in words.Skip(1)) Add(what, Rule.Free);
                    break;
                case "ask":
                    Rule ask = Rule.Ask(words[1]);
                    foreach (string what in words.Skip(2)) Add(what, ask);
                    break;
                case "read":
                    foreach (string what in words.Skip(2)) Add(what, new Rule { Verdict = Verdict.Allow, ReadOnly = true, Kind = words[1] });
                    break;
                case "swap":
                    Add(words[1], new Rule { Verdict = Verdict.Swap, Function = words[2], Kind = KindOfSwap(words[2]) });
                    break;
                case "check":
                    var filters = words.Skip(1).Where(w => !w.Contains("::")).Select(w => w.Split(':')).ToDictionary(
                        w => w[0] == "this" ? Rule.This : w[0] == "result" ? Rule.Result : int.Parse(w[0]), w => w[1]);
                    var check = new Rule { Verdict = Verdict.Check, Filters = filters, Kind = KindOfFilter(filters.Values.First()) };
                    foreach (string what in words.Skip(1).Where(w => w.Contains("::"))) Add(what, check);
                    break;
                default:
                    throw new InvalidDataException("policy.txt: " + line);
            }
        }

        private static void Add(string what, Rule rule)
        {
            int member = what.IndexOf("::", StringComparison.Ordinal);
            if (member >= 0)
            {
                string type = what.Substring(0, member);
                if (!Members.TryGetValue(type, out List<MemberRule> rules)) Members[type] = rules = new List<MemberRule>();
                rules.Add(new MemberRule { Names = what.Substring(member + 2).Split('|'), Rule = rule });
            }
            else if (what == "global.") Set(Spaces, "", rule);
            else if (what.EndsWith(".*")) Set(Trees, what.Substring(0, what.Length - 2), rule);
            else if (what.EndsWith(".")) Set(Spaces, what.Substring(0, what.Length - 1), rule);
            else Set(Types, what, rule);
        }

        private static void Set(Dictionary<string, Rule> rules, string key, Rule rule)
        {
            if (!rules.ContainsKey(key)) rules[key] = rule;
        }

        // What to ask for where a filter cannot be put in between, for example when a delegate is made of the function.
        private static string KindOfFilter(string filter)
        {
            switch (filter)
            {
                case "url": return "internet";
                case "code": case "codefile": case "type": case "json": case "method": case "made": case "tree": case "clean": case "message": case "own": case "press": return "code";
                default: return "files";
            }
        }

        private static string KindOfSwap(string function)
        {
            if (function == "OpenLink") return "links";
            if (function.StartsWith("Private") || function.EndsWith("Json") || function == "PickFile" || function == "IsThere") return "files";
            return function.StartsWith("No") ? "computer" : "code";
        }

        // ---- answering ----

        /// <summary>The name of a type as policy.txt writes it: nested types with a plus, generic ones without the number of their arguments.</summary>
        public static string Plain(string name)
        {
            int tick = name.IndexOf('`');
            if (tick < 0) return name;
            var text = new System.Text.StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
            {
                if (name[i] == '`') { while (i + 1 < name.Length && char.IsDigit(name[i + 1])) i++; continue; }
                text.Append(name[i]);
            }
            return text.ToString();
        }

        /// <summary>
        /// Classes and functions with names that nobody can write: the compiler has made them up, for example for the inside of
        /// a coroutine. Taken on their own they would do what the function around them may not. Values of properties are no danger.
        /// </summary>
        private static bool IsMadeUp(string type, string member) => type.IndexOf('<') >= 0 || member != null && member.Length > 0 && member[0] == '<' && !member.EndsWith(">k__BackingField", StringComparison.Ordinal);

        /// <param name="type">full name in the form of Plain()</param>
        public static Rule ForMember(string assembly, string type, string member)
        {
            if (IsMadeUp(type, member)) return Rule.Ask("code");
            if (Members.TryGetValue(type, out List<MemberRule> rules))
                foreach (MemberRule rule in rules)
                    if (rule.Names.Any(n => Fits(n, member))) return InGame(assembly, type) ? rule.Rule : Unknown;
            return ForType(assembly, type);
        }

        public static Rule ForType(string assembly, string type)
        {
            if (!InGame(assembly, type)) return Unknown;
            if (IsMadeUp(type, null)) return Rule.Ask("code");
            for (string name = type; ; name = name.Substring(0, name.LastIndexOf('+')))
            {
                if (Types.TryGetValue(name, out Rule rule)) return rule;
                if (name.IndexOf('+') < 0) break;
            }
            string outer = type.Split('+')[0];
            int dot = outer.LastIndexOf('.');
            string space = dot < 0 ? "" : outer.Substring(0, dot);
            if (Spaces.TryGetValue(space, out Rule here)) return here;
            for (; space.Length > 0; space = space.IndexOf('.') < 0 ? "" : space.Substring(0, space.LastIndexOf('.')))
                if (Trees.TryGetValue(space, out Rule above)) return above;
            return Unknown;
        }

        // Types without a namespace are known only by their name, so they have to come from the game itself.
        private static bool InGame(string assembly, string type) => type.Split('+')[0].IndexOf('.') >= 0 || Game.Contains(assembly);

        private static bool Fits(string pattern, string name)
        {
            int star = pattern.IndexOf('*');
            if (star < 0) return pattern == name;
            string before = pattern.Substring(0, star), rest = pattern.Substring(star + 1);
            if (!name.StartsWith(before, StringComparison.Ordinal)) return false;
            string left = name.Substring(before.Length);
            foreach (string part in rest.Split('*'))
            {
                int at = left.IndexOf(part, StringComparison.Ordinal);
                if (at < 0) return false;
                left = left.Substring(at + part.Length);
            }
            return rest.Length == 0 || rest.EndsWith("*") || name.EndsWith(rest.Substring(rest.LastIndexOf('*') + 1), StringComparison.Ordinal);
        }

        /// <summary>
        /// Hidden members: free in the game itself, which is what mods are about, but not in the system or the engine. There
        /// they would open ways around the rules, for example by putting a call into an event by hand.
        /// </summary>
        public static Rule ForHidden(string assembly, string fieldType)
        {
            if (fieldType != null && IsAddress(fieldType)) return Rule.Ask("native");
            if (Game.Contains(assembly) || assembly == "UnityEngine.UI" || assembly == "Unity.TextMeshPro" || assembly == "Unity.Postprocessing.Runtime") return Rule.Free;
            return Rule.Ask("code");
        }

        /// <summary>A number that is taken for a place in memory.</summary>
        public static bool IsAddress(string type) => type == "System.IntPtr" || type == "System.UIntPtr" || type.EndsWith("*", StringComparison.Ordinal) || type.EndsWith("*&", StringComparison.Ordinal);

        /// <summary>For the tests: everything that is written in policy.txt.</summary>
        public static IEnumerable<KeyValuePair<string, string[]>> AllMembers() =>
            Members.SelectMany(m => m.Value.Select(r => new KeyValuePair<string, string[]>(m.Key, r.Names)));

        public static IEnumerable<string> AllTypes() => Types.Keys;
        public static bool FitsName(string pattern, string name) => Fits(pattern, name);

        // ---- reflection ----

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<MemberInfo, Rule> Known =
            new System.Collections.Concurrent.ConcurrentDictionary<MemberInfo, Rule>();

        /// <summary>The rule for something a mod has found by reflection. Members of mods are not judged here.</summary>
        public static Rule For(MemberInfo member) => IsReal(member) ? Known.GetOrAdd(member, Judge) : Rule.Ask("code");

        /// <summary>
        /// A mod can make classes of its own that pretend to be a type or a function and lie about what they stand for. Only
        /// those of the runtime are believed.
        /// </summary>
        public static bool IsReal(MemberInfo member) => member.GetType().Assembly == typeof(object).Assembly && !(member is System.Reflection.Emit.TypeBuilder) && !(member is System.Reflection.Emit.MethodBuilder);

        private static Rule Judge(MemberInfo member)
        {
            Type type = member as Type ?? member.DeclaringType;
            if (type == null) return Rule.Ask("code"); // functions of a module, not of a type
            while (type.HasElementType) type = type.GetElementType();
            if (type.IsGenericParameter) return Rule.Free;
            if (type.IsGenericType) type = type.GetGenericTypeDefinition();
            string assembly = type.Assembly.GetName().Name, name = Plain(type.FullName ?? type.Name);
            if (type.Assembly == typeof(Policy).Assembly || assembly.StartsWith("EasyModLoader", StringComparison.Ordinal)) return Rule.Ask("loader");
            if (!Loading.IsOfGame(type.Assembly)) return Rule.Ask("code"); // names prove nothing: any library may contain a "UnityEngine.Something"

            Rule secret = type.IsVisible ? null : ForHidden(assembly, null);
            if (secret != null && secret.Verdict == Verdict.Ask) return secret;
            if (member is Type) return Harmless(type) ? Rule.Free : ForType(assembly, name);

            if (member is FieldInfo field)
            {
                Rule rule = field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly ? Rule.Free : ForHidden(assembly, field.FieldType.FullName ?? "");
                if (rule.Verdict == Verdict.Ask) return rule;
                return Harmless(type) ? Rule.Free : ForMember(assembly, name, member.Name);
            }
            if (member is MethodBase method)
            {
                Rule rule = method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly ? Rule.Free : ForHidden(assembly, null);
                if (rule.Verdict == Verdict.Ask) return rule;
                if (Harmless(type)) return Rule.Free;
                if (type != typeof(IntPtr) && type != typeof(UIntPtr) && method.GetParameters().Any(p => IsAddress(p.ParameterType.FullName ?? ""))) return Rule.Ask("native");
            }
            return ForMember(assembly, name, member.Name);
        }

        public static bool Harmless(Type type) => type.IsEnum || typeof(MulticastDelegate).IsAssignableFrom(type) && type != typeof(MulticastDelegate) || typeof(Exception).IsAssignableFrom(type);
    }
}
