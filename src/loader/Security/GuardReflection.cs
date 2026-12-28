using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

namespace EasyModLoader
{
    // Reflection: a mod may look at everything, but what it calls, reads or sets this way is judged as if it had been written
    // out in its code. "Type.GetType("System.IO.File").GetMethod("Delete").Invoke(...)" is no way around the rules.
    public static partial class Guard
    {
        internal static string Name(MemberInfo member) => (member.DeclaringType?.FullName ?? "?") + "." + member.Name;

        /// <summary>Members of the mod itself, and of other mods, are free: their own code has been checked.</summary>
        internal static Rule RuleOf(MemberInfo member)
        {
            if (!Policy.IsReal(member)) return Rule.Ask("code");
            Type type = member.DeclaringType;
            if (type == null || !Sandbox.IsMod(type.Assembly)) return Policy.For(member);
            if (type.Name == Loading.Helper) return Rule.Ask("loader");
            return member is MethodBase method && (method.Attributes & MethodAttributes.PinvokeImpl) != 0 ? Rule.Ask("native") : Rule.Free;
        }

        // ---- calls ----

        public static object Invoke(MethodBase method, object target, object[] arguments, Sandbox box) =>
            Invoke(method, target, BindingFlags.Default, null, arguments, null, box);

        public static object Invoke(MethodBase method, object target, BindingFlags flags, Binder binder, object[] arguments, CultureInfo culture, Sandbox box)
        {
            if (method == null) throw new NullReferenceException();
            binder = null; // one made by the mod could change the arguments after they have been looked at
            if (method.IsGenericMethod) foreach (Type argument in method.GetGenericArguments()) About(argument, box);
            Rule rule = RuleOf(method);
            switch (rule.Verdict)
            {
                case Verdict.Ask:
                    box.Demand(rule.Kind, Name(method));
                    break;
                case Verdict.Check:
                    object[] mine = arguments;
                    arguments = (object[])arguments?.Clone();
                    foreach (KeyValuePair<int, string> filter in rule.Filters)
                    {
                        if (filter.Key == Rule.This) target = Filter(filter.Value, target, arguments, box);
                        else if (filter.Key >= 0 && arguments != null && filter.Key < arguments.Length) arguments[filter.Key] = Filter(filter.Value, arguments[filter.Key], arguments, box);
                    }
                    object result = method.Invoke(target, flags, binder, arguments, culture);
                    GiveBack(method, arguments, mine);
                    return rule.Filters.TryGetValue(Rule.Result, out string last) ? Filter(last, result, arguments, box) : result;
                case Verdict.Swap:
                    return CallReplacement(rule, method, target, arguments, box);
            }
            return method.Invoke(target, flags, binder, arguments, culture);
        }

        /// <summary>The X of AddComponent&lt;X&gt;().</summary>
        private static void About(Type type, Sandbox box)
        {
            if (Policy.IsReal(type) && (Sandbox.IsMod(type.Assembly) || type.IsAbstract || type.IsValueType)) return;
            Rule rule = Policy.For(type);
            if (rule.Verdict == Verdict.Ask) box.Demand(rule.Kind, type.FullName);
        }

        // Arguments passed by reference have to come back to the mod in its own array.
        private static void GiveBack(MethodBase method, object[] from, object[] to)
        {
            if (from == null) return;
            ParameterInfo[] parameters = method.GetParameters();
            for (int i = 0; i < from.Length && i < parameters.Length; i++)
                if (parameters[i].ParameterType.IsByRef) to[i] = from[i];
        }

        private static object CallReplacement(Rule rule, MethodBase method, object target, object[] arguments, Sandbox box)
        {
            MethodInfo ours = Functions.Replacement(rule.Function, method);
            if (ours == null) { box.Demand(rule.Kind, Name(method)); return method.Invoke(target, arguments); }
            if (ours.IsGenericMethodDefinition) ours = ours.MakeGenericMethod(method.GetGenericArguments());
            var all = new List<object>();
            if (!method.IsStatic && !method.IsConstructor) all.Add(target);
            if (arguments != null) all.AddRange(arguments);
            all.Add(box);
            return ours.Invoke(null, all.ToArray());
        }

        /// <summary>The same filters as in the rewritten code, chosen by the kind of value.</summary>
        private static object Filter(string name, object value, object[] arguments, Sandbox box)
        {
            var text = value as string;
            switch (name)
            {
                case "read": return text != null ? Read(text, box) : value is FileSystemInfo a ? ReadInfo(a, box) : value;
                case "write": return text != null ? Write(text, box) : value is FileSystemInfo b ? WriteInfo(b, box) : value;
                case "exists": return Exists(text, box);
                case "path": return AnyPath(text, box);
                case "asset": return Asset(text, box);
                case "pattern": return text != null ? Pattern(text, box) : value;
                case "open":
                    FileMode mode = arguments?.OfType<FileMode>().Cast<FileMode?>().FirstOrDefault() ?? FileMode.OpenOrCreate;
                    FileAccess access = arguments?.OfType<FileAccess>().Cast<FileAccess?>().FirstOrDefault() ?? FileAccess.ReadWrite;
                    if (text != null) return Open(text, mode, access, box);
                    if (value is FileInfo file) return OpenInfo(file, mode, access, box);
                    box.Demand("native", "open a file by its handle");
                    return value;
                case "url": return text != null ? Url(text, box) : value is Uri uri ? UrlOf(uri, box) : value;
                case "code": return value is byte[] image ? Code(image, box) : text != null ? CodeName(text, box) : value is AssemblyName name1 ? CodeNameOf(name1, box) : value;
                case "codefile": return CodeFile(text, box);
                case "nothing": return value is byte[] ? null : value;
                case "json": return Json(text, box);
                case "message": return text != null ? Message(text, box) : value;
                case "type": if (text != null) box.Demand("code", "make a " + text); return value is Type type ? TypeOf(type, box) : value is Type[] types ? TypesOf(types, box) : value;
                case "own": return Own(value, box);
                case "press": return Press(value, box);
                case "method": return Method(value as MethodInfo, box);
                case "made": return Made(value as Delegate, box);
                case "tree": return Tree(value as LambdaExpression, box);
                case "clean": return Clean(value, box);
                case "target": return Target(value, box);
                case "name": return CodeName(text, box);
                default: throw new InvalidOperationException("unknown filter " + name);
            }
        }

        public static object Construct(ConstructorInfo constructor, object[] arguments, Sandbox box) =>
            Construct(constructor, BindingFlags.Default, null, arguments, null, box);

        public static object Construct(ConstructorInfo constructor, BindingFlags flags, Binder binder, object[] arguments, CultureInfo culture, Sandbox box)
        {
            if (constructor == null) throw new NullReferenceException();
            binder = null;
            Rule rule = RuleOf(constructor);
            if (rule.Verdict == Verdict.Ask) box.Demand(rule.Kind, Name(constructor));
            if (rule.Verdict == Verdict.Check)
            {
                arguments = (object[])arguments?.Clone();
                foreach (KeyValuePair<int, string> filter in rule.Filters.Where(f => f.Key >= 0 && arguments != null && f.Key < arguments.Length))
                    arguments[filter.Key] = Filter(filter.Value, arguments[filter.Key], arguments, box);
            }
            return constructor.Invoke(flags, binder, arguments, culture);
        }

        // ---- properties, fields, events ----

        public static object GetProperty(PropertyInfo property, object target, Sandbox box) => GetProperty(property, target, null, box);

        public static object GetProperty(PropertyInfo property, object target, object[] index, Sandbox box) =>
            GetProperty(property, target, BindingFlags.Default, null, index, null, box);

        public static object GetProperty(PropertyInfo property, object target, BindingFlags flags, Binder binder, object[] index, CultureInfo culture, Sandbox box)
        {
            MethodInfo get = Accessor(property.GetGetMethod(true), property);
            return IsPlain(get) ? property.GetValue(target, flags, null, index, culture) : Invoke(get, target, flags, binder, index, culture, box);
        }

        public static void SetProperty(PropertyInfo property, object target, object value, Sandbox box) => SetProperty(property, target, value, null, box);

        public static void SetProperty(PropertyInfo property, object target, object value, object[] index, Sandbox box) =>
            SetProperty(property, target, value, BindingFlags.Default, null, index, null, box);

        public static void SetProperty(PropertyInfo property, object target, object value, BindingFlags flags, Binder binder, object[] index, CultureInfo culture, Sandbox box)
        {
            MethodInfo set = Accessor(property.GetSetMethod(true), property);
            if (IsPlain(set)) property.SetValue(target, value, flags, null, index, culture);
            else Invoke(set, target, flags, binder, (index ?? new object[0]).Concat(new[] { value }).ToArray(), culture, box);
        }

        private static MethodInfo Accessor(MethodInfo accessor, PropertyInfo property) => accessor ?? throw new ArgumentException("the property " + Name(property) + " cannot be used this way");
        private static bool IsPlain(MethodInfo method) => RuleOf(method).Verdict == Verdict.Allow;

        public static object GetField(FieldInfo field, object target, Sandbox box)
        {
            Look(field, box);
            return field.GetValue(target);
        }

        public static void SetField(FieldInfo field, object target, object value, Sandbox box)
        {
            Look(field, box, true);
            field.SetValue(target, value);
        }

        public static void SetField(FieldInfo field, object target, object value, BindingFlags flags, Binder binder, CultureInfo culture, Sandbox box)
        {
            Look(field, box, true);
            field.SetValue(target, value, flags, null, culture);
        }

        private static void Look(FieldInfo field, Sandbox box, bool write = false)
        {
            if (field == null) throw new NullReferenceException();
            Rule rule = RuleOf(field);
            // Also what is only readable for a compiler. The system relies on some of those values, for example on how a path is written.
            bool constant = field.IsInitOnly && !Sandbox.IsMod(field.DeclaringType.Assembly) && field.DeclaringType.Assembly != typeof(ModAPI).Assembly;
            if (rule.Verdict != Verdict.Allow || write && (rule.ReadOnly || constant)) box.Demand(rule.Kind ?? "code", Name(field));
        }

        public static void AddHandler(EventInfo changed, object target, Delegate handler, Sandbox box)
        {
            Method(changed.GetAddMethod(true), box);
            changed.AddEventHandler(target, handler);
        }

        public static void RemoveHandler(EventInfo changed, object target, Delegate handler, Sandbox box)
        {
            Method(changed.GetRemoveMethod(true), box);
            changed.RemoveEventHandler(target, handler);
        }
    }

    /// <summary>Finds the function of Guard that a rule names and that fits the call it is meant for.</summary>
    public static class Functions
    {
        private static readonly ILookup<string, MethodInfo> All = typeof(Guard).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly).ToLookup(m => m.Name);

        /// <summary>A replacement takes the object (if there is one), all arguments, and the sandbox.</summary>
        public static MethodInfo Replacement(string name, MethodBase method)
        {
            var wanted = new List<string>();
            if (!method.IsStatic && !method.IsConstructor) wanted.Add(Text(method.DeclaringType));
            wanted.AddRange(method.GetParameters().Select(p => Text(p.ParameterType)));
            return Replacement(name, wanted, method.IsGenericMethod ? method.GetGenericArguments().Length : 0);
        }

        /// <param name="parameters">as written by Text()</param>
        public static MethodInfo Replacement(string name, IList<string> parameters, int generics) => All[name].FirstOrDefault(m =>
        {
            ParameterInfo[] has = m.GetParameters();
            return has.Length == parameters.Count + 1 && (m.IsGenericMethodDefinition ? m.GetGenericArguments().Length : 0) == generics
                && has.Take(has.Length - 1).Select(p => Text(p.ParameterType)).SequenceEqual(parameters);
        });

        /// <summary>Every filter by the name it has in policy.txt and the type of value it works on; null when it has nothing to do there.</summary>
        public static MethodInfo Filter(string name, string type, bool reference)
        {
            string function = null;
            bool text = type == "System.String", file = type == "System.IO.FileInfo" || type == "System.IO.DirectoryInfo" || type == "System.IO.FileSystemInfo";
            switch (name)
            {
                case "read": function = text ? "Read" : file ? "ReadInfo" : null; break;
                case "write": function = text ? "Write" : file ? "WriteInfo" : null; break;
                case "exists": function = "Exists"; break;
                case "path": function = "AnyPath"; break;
                case "asset": function = "Asset"; break;
                case "pattern": function = text ? "Pattern" : null; break;
                case "open": function = text ? "Open" : file ? "OpenInfo" : null; break;
                case "url": function = text ? "Url" : type == "System.Uri" ? "UrlOf" : null; break;
                case "code": function = type == "System.Byte[]" ? "Code" : text ? "CodeName" : type == "System.Reflection.AssemblyName" ? "CodeNameOf" : null; break;
                case "codefile": function = "CodeFile"; break;
                case "nothing": function = type == "System.Byte[]" ? "Nothing" : null; break;
                case "json": function = "Json"; break;
                case "message": function = text ? "Message" : null; break;
                case "type": function = type == "System.Type" ? "TypeOf" : type == "System.Type[]" ? "TypesOf" : null; break;
                case "own": function = "Own"; break;
                case "press": function = "Press"; break;
                case "method": function = "Method"; break;
                case "made": function = "Made"; break;
                case "tree": function = "Tree"; break;
                case "clean": function = "Clean"; break;
                case "target": function = "Target"; break;
                case "name": function = "CodeName"; break;
            }
            return function == null ? null : All[function].First();
        }

        /// <summary>For values a filter cannot look at: what the mod needs permission for instead. Null when they are harmless.</summary>
        public static string Unfiltered(string name, string type) =>
            name == "open" && type != "System.String" && type != "System.IO.FileInfo" ? "native" : name == "type" && type == "System.String" ? "code" : null;

        /// <summary>The name of a type in a form that Cecil can produce as well.</summary>
        public static string Text(Type type)
        {
            if (type.IsByRef) return Text(type.GetElementType()) + "&";
            if (type.IsArray) return Text(type.GetElementType()) + "[]";
            if (type.IsGenericParameter) return "!" + type.GenericParameterPosition;
            if (type.IsGenericType && !type.IsGenericTypeDefinition) return Policy.Plain(type.GetGenericTypeDefinition().FullName) + "<" + string.Join(",", type.GetGenericArguments().Select(Text)) + ">";
            return Policy.Plain(type.FullName);
        }
    }
}
