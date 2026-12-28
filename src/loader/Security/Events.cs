using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace EasyModLoader
{
    /// <summary>
    /// A button in an asset bundle may carry the instruction "when pressed, call System.IO.File.Delete with this text": Unity
    /// stores such calls in the event itself and makes them past every check of the code. Here they are switched off, unless
    /// they call something the mod could call anyway.
    /// </summary>
    internal static class Events
    {
        private static readonly ConcurrentDictionary<Type, FieldInfo[]> Interesting = new ConcurrentDictionary<Type, FieldInfo[]>();

        public static void Clean(object loaded, Sandbox box)
        {
            if (loaded is GameObject made) CleanObject(made, box);
            else if (loaded is Component component) CleanObject(component.gameObject, box);
            else if (loaded is AssetBundle || loaded is Texture || loaded is Sprite || loaded is AudioClip || loaded is Mesh || loaded is Material || loaded is Shader) { }
            else if (loaded is Object asset) CleanFields(asset, box, 0);
            else if (loaded is IEnumerable many) foreach (object one in many) if (one is Object) Clean(one, box);
        }

        private static void CleanObject(GameObject made, Sandbox box)
        {
            foreach (Component component in made.GetComponentsInChildren<Component>(true))
            {
                if (!component) continue;
                Type type = component.GetType();
                if (component is MonoBehaviour && !Sandbox.IsMod(type.Assembly) && Policy.For(type).Verdict == Verdict.Ask)
                {
                    // Parts of the game that open files and programs have no place in a mod's bundle.
                    Object.DestroyImmediate(component, true);
                    box?.Note("code", "a hidden " + type.Name + " in an asset bundle");
                }
                else CleanFields(component, box, 0);
            }
        }

        /// <summary>For scenes that do not come with the game but from a bundle.</summary>
        public static void CleanScene(Scene scene, Sandbox box)
        {
            foreach (GameObject root in scene.GetRootGameObjects()) CleanObject(root, box);
        }

        private static void CleanFields(object holder, Sandbox box, int depth)
        {
            if (holder == null || depth > 5) return;
            foreach (FieldInfo field in Interesting.GetOrAdd(holder.GetType(), FieldsOf))
            {
                object value = field.GetValue(holder);
                if (value is UnityEventBase found) Disarm(found, box);
                else if (value is IList list) foreach (object item in list) { if (item is UnityEventBase one) Disarm(one, box); else CleanFields(item, box, depth + 1); }
                else CleanFields(value, box, depth + 1);
            }
        }

        // Fields that are an event, or data (not other Unity objects) that may hold one.
        private static FieldInfo[] FieldsOf(Type type)
        {
            var fields = Enumerable.Empty<FieldInfo>();
            for (Type at = type; at != null && at != typeof(object) && at != typeof(Object); at = at.BaseType)
                fields = fields.Concat(at.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly));
            return fields.Where(f =>
            {
                Type kind = f.FieldType.IsArray ? f.FieldType.GetElementType() : f.FieldType.IsGenericType && typeof(IList).IsAssignableFrom(f.FieldType) ? f.FieldType.GetGenericArguments()[0] : f.FieldType;
                return typeof(UnityEventBase).IsAssignableFrom(kind) || !kind.IsPrimitive && !kind.IsEnum && kind != typeof(string) && !typeof(Object).IsAssignableFrom(kind)
                    && kind.IsSerializable && kind.Assembly != typeof(object).Assembly && !typeof(Delegate).IsAssignableFrom(kind);
            }).ToArray();
        }

        private static void Disarm(UnityEventBase found, Sandbox box)
        {
            for (int i = 0; i < found.GetPersistentEventCount(); i++)
            {
                if (Stored(found, i) == null) continue;
                found.SetPersistentListenerState(i, UnityEventCallState.Off);
                box?.Note("code", "a hidden call of " + found.GetPersistentMethodName(i) + " in an asset bundle");
            }
        }

        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly MethodInfo Find = typeof(UnityEventBase).GetMethods(Hidden).First(m => m.Name == "FindMethod" && m.GetParameters().Length == 1);

        /// <summary>What the mod would need permission for if it made this stored call itself; null when it is harmless.</summary>
        private static Rule Stored(UnityEventBase found, int i)
        {
            object group = Part(found, "m_PersistentCalls"), call = ((IList)Part(group, "m_Calls"))[i];
            // The names of the types come from the file. A path in them would make the runtime load any library.
            foreach (object name in new[] { Part(call, "m_TargetAssemblyTypeName"), Part(Part(call, "m_Arguments"), "m_ObjectArgumentAssemblyTypeName") })
                if (name is string text && (text.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || text.Contains(".."))) return Rule.Ask("code");
            var method = (MethodInfo)Find.Invoke(found, new[] { call });
            if (method == null) return null; // there is no such function, so nothing is called
            Rule rule = Guard.RuleOf(method);
            return rule.Verdict == Verdict.Allow ? null : rule;
        }

        private static object Part(object of, string name)
        {
            for (Type at = of?.GetType(); at != null; at = at.BaseType)
                if (at.GetField(name, Hidden) is FieldInfo field) return field.GetValue(of);
            return null;
        }

        // ---- buttons of the game ----

        /// <summary>What a mod would need permission for if it did itself what this event does; null when it is harmless.</summary>
        public static Rule Behind(UnityEventBase raised)
        {
            for (int i = 0; i < raised.GetPersistentEventCount(); i++) if (Stored(raised, i) is Rule stored) return stored;
            if (!(Part(Part(raised, "m_Calls"), "m_RuntimeCalls") is IEnumerable all)) return null;
            foreach (object call in all)
            foreach (FieldInfo field in call.GetType().GetFields(Hidden | BindingFlags.Public))
                if (field.GetValue(call) is Delegate listeners)
                    foreach (Delegate one in listeners.GetInvocationList().Where(d => d.Method.DeclaringType?.Name != Loading.Helper)) // those look at their arguments themselves
                        if (Guard.RuleOf(one.Method) is Rule rule && rule.Verdict != Verdict.Allow) return rule;
            return null;
        }

        public static Rule Behind(Component part)
        {
            if (part is UnityEngine.UI.Button button) return Behind(button.onClick);
            Rule rule = Sandbox.IsMod(part.GetType().Assembly) ? Rule.Free : Policy.For(part.GetType());
            return rule.Verdict == Verdict.Allow ? null : rule;
        }
    }
}
