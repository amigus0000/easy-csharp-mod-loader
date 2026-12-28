using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Mono.Cecil;

namespace EasyModLoader.Check
{
    /// <summary>
    /// A compiler never takes a text for a number or one object for another. Somebody who writes the instructions of a
    /// library by hand can do that, and from there reach any place in memory. The runtime of the game knows how to tell such
    /// code apart, it just does not look unless it is asked to.
    /// </summary>
    internal static class Verifier
    {
        private const int Relaxed = 32, AnyVisibility = 64;
        private const string Mark = "~probe~"; // in front of the names of the copies that are only looked at

        [DllImport("libmonobdwgc-2.0.so.1", EntryPoint = "mono_method_verify")] private static extern IntPtr VerifyOnLinux(IntPtr method, int level);
        [DllImport("libmonobdwgc-2.0.so.1", EntryPoint = "mono_free_verify_list")] private static extern void FreeOnLinux(IntPtr list);
        [DllImport("mono-2.0-bdwgc", EntryPoint = "mono_method_verify")] private static extern IntPtr VerifyOnWindows(IntPtr method, int level);
        [DllImport("mono-2.0-bdwgc", EntryPoint = "mono_free_verify_list")] private static extern void FreeOnWindows(IntPtr list);

        /// <summary>The functions that break the rules, each with what is wrong. A copy of the library is loaded for that, but nothing of it runs.</summary>
        public static Dictionary<MethodDefinition, string> Find(ModuleDefinition module, Libraries libraries)
        {
            var known = new Dictionary<string, Assembly>();
            Assembly Neighbour(object sender, ResolveEventArgs request)
            {
                string name = new AssemblyName(request.Name).Name;
                if (!name.StartsWith(Mark, StringComparison.Ordinal)) return null;
                if (!known.TryGetValue(name, out Assembly found)) known[name] = found = libraries.Open(name.Substring(Mark.Length)) is ModuleDefinition other ? Load(other, libraries) : null;
                return found;
            }
            AppDomain.CurrentDomain.AssemblyResolve += Neighbour;
            try
            {
                Module copy = Load(module, libraries).ManifestModule;
                var bad = new Dictionary<MethodDefinition, string>();
                foreach (MethodDefinition method in module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody))
                {
                    string problem;
                    try { problem = Problem(copy.ResolveMethod(method.MetadataToken.ToInt32()), method.ReturnType.IsByReference); }
                    catch (Exception e) when (!(e is DllNotFoundException || e is EntryPointNotFoundException)) { problem = "Could not load it: " + e.GetType().Name; }
                    if (problem != null) bad[method] = problem;
                }
                return bad;
            }
            finally { AppDomain.CurrentDomain.AssemblyResolve -= Neighbour; }
        }

        /// <summary>Under a name of its own, because the runtime hands out only one library per name.</summary>
        private static Assembly Load(ModuleDefinition module, Libraries libraries)
        {
            string name = module.Assembly.Name.Name;
            string[] references = module.AssemblyReferences.Select(r => r.Name).ToArray();
            using (var image = new MemoryStream())
            {
                try
                {
                    module.Assembly.Name.Name = Mark + Guid.NewGuid().ToString("N");
                    foreach (AssemblyNameReference reference in module.AssemblyReferences.Where(r => libraries.IsOwn(r.Name))) reference.Name = Mark + reference.Name;
                    module.Write(image); // also gives the functions the numbers they are found by afterwards
                }
                finally
                {
                    module.Assembly.Name.Name = name;
                    for (int i = 0; i < references.Length; i++) module.AssemblyReferences[i].Name = references[i];
                }
                return Assembly.Load(image.ToArray());
            }
        }

        /// <summary>Whether a problem only says that something is not there. Such a function could not run anyway.</summary>
        public static bool IsMissing(string problem) => problem.StartsWith("Could not", StringComparison.Ordinal) || problem.StartsWith("Cannot load", StringComparison.Ordinal);

        /// <summary>Null when the code is fine.</summary>
        private static string Problem(MethodBase method, bool givesReference)
        {
            IntPtr handle = method.MethodHandle.Value, list = Platform.Windows ? VerifyOnWindows(handle, Relaxed | AnyVisibility) : VerifyOnLinux(handle, Relaxed | AnyVisibility);
            if (list == IntPtr.Zero) return null;
            try
            {
                for (IntPtr at = list; at != IntPtr.Zero; at = Marshal.ReadIntPtr(at, IntPtr.Size)) // a list of pointers to { text, status }
                {
                    string text = Marshal.PtrToStringAnsi(Marshal.ReadIntPtr(Marshal.ReadIntPtr(at))) ?? "?";
                    // Two things that newer compilers do and that are harmless: a reference to a variable that does not leave the
                    // function, and one to a read-only field of the library itself. For those of others see Inspector.IsConstant.
                    if (!givesReference && text.StartsWith("Cannot store an unsafe ret byref", StringComparison.Ordinal) || text.StartsWith("Cannot take the address of a init-only field", StringComparison.Ordinal)) continue;
                    return text;
                }
                return null;
            }
            finally { if (Platform.Windows) FreeOnWindows(list); else FreeOnLinux(list); }
        }
    }
}
