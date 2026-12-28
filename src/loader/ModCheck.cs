using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace EasyModLoader
{
    /// <summary>Compiles and checks a whole mod: its scripts, the libraries it brings, and what else lies in its folder.</summary>
    internal static class ModCheck
    {
        public static CheckResult Run(CSharpMod mod)
        {
            string file = Path.Combine(Paths.Cache, mod.Hash + "-" + Loading.Hash(Encoding.UTF8.GetBytes(mod.Key)).Substring(0, 8));
            CheckResult result = Loading.Recall(file);
            if (result != null && result.Errors.Length == 0) return result;

            result = Loading.Checker.Check(new CheckJob
            {
                Name = AssemblyName(mod), Key = mod.Key, Folder = mod.Folder, Sources = mod.Sources, References = Loading.References, Libraries = mod.Libraries
            });
            if (result.Errors.Length > 0) return result;

            var seen = new HashSet<string>(result.Findings.Select(f => f.ToString()));
            // The libraries of a mod are checked now, so the player hears about them before anything runs.
            foreach (string library in mod.Libraries.Where(l => !File.Exists(Path.Combine(Paths.Managed, Path.GetFileName(l)))))
                foreach (Finding found in Loading.CheckLibrary(File.ReadAllBytes(library), mod.Key, mod.Meta.Name, mod.Folder).Findings)
                    if (seen.Add(found.ToString())) result.Findings.Add(found);
            foreach (string program in Programs(mod.Folder).Take(5)) result.Findings.Add(new Finding("programs", program));
            Loading.Remember(file, result);
            return result;
        }

        /// <summary>Programs that lie around in a mod folder. The mod cannot start them, but they are meant to be started by somebody.</summary>
        private static IEnumerable<string> Programs(string folder)
        {
            string[] scripts = { ".bat", ".cmd", ".ps1", ".vbs", ".js", ".hta", ".lnk", ".scr", ".msi", ".jar", ".reg", ".sh" };
            foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                bool program = scripts.Contains(Path.GetExtension(file).ToLowerInvariant());
                if (!program && !file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                {
                    var start = new byte[4];
                    using (FileStream content = File.OpenRead(file)) if (content.Read(start, 0, 4) < 4) continue;
                    program = start[0] == 'M' && start[1] == 'Z' || start[0] == 0x7F && start[1] == 'E' && start[2] == 'L' && start[3] == 'F' || start[0] == '#' && start[1] == '!';
                }
                if (program) yield return Path.GetFileName(file);
            }
        }

        private static string AssemblyName(CSharpMod mod)
        {
            var name = new string(mod.Meta.Name.Where(c => c < 128 && char.IsLetterOrDigit(c)).ToArray());
            return (name.Length == 0 ? "Mod" : name) + "_" + mod.Hash.Substring(0, 12);
        }

        /// <summary>What mods could always use, plus the rest of the Unity modules.</summary>
        public static string[] References()
        {
            string[] names =
            {
                "mscorlib", "System", "System.Core", "System.Numerics", "netstandard", "System.IO.Compression", "Assembly-CSharp", "Assembly-CSharp-firstpass", "ModModels",
                "Newtonsoft.Json", "NaughtyAttributes.Core", "Unity.TextMeshPro", "Unity.Postprocessing.Runtime", "Unity.Mathematics",
                "Unity.RenderPipelines.Universal.Runtime", "Unity.RenderPipelines.Core.Runtime"
            };
            return names.Select(n => Path.Combine(Paths.Managed, n + ".dll")).Concat(Directory.GetFiles(Paths.Managed, "UnityEngine*.dll")).Where(File.Exists)
                .Concat(new[] { Path.Combine(Paths.Version, "EasyModLoader.dll") }).ToArray();
        }
    }
}
