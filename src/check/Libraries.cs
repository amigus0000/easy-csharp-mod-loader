using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;

namespace EasyModLoader.Check
{
    /// <summary>Looks up what the code of a mod refers to: first in the game, then among the libraries of the mod.</summary>
    internal sealed class Libraries : IAssemblyResolver
    {
        private static readonly Dictionary<string, AssemblyDefinition> OfGame = new Dictionary<string, AssemblyDefinition>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, AssemblyDefinition> ofMod = new Dictionary<string, AssemblyDefinition>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, byte[]> images = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase); // of the libraries of the mod
        private static string folder;

        public Libraries(CheckJob job)
        {
            lock (OfGame)
            {
                if (folder != Paths.Managed) OfGame.Clear();
                folder = Paths.Managed;
            }
            foreach (string file in job.Libraries)
            {
                try
                {
                    byte[] image = File.ReadAllBytes(file);
                    AssemblyDefinition library = AssemblyDefinition.ReadAssembly(new MemoryStream(image), new ReaderParameters { AssemblyResolver = this });
                    // A library that takes the name of one of the game would never be loaded, so it must not count as the mod's own.
                    if (Game(library.Name.Name) != null || ofMod.ContainsKey(library.Name.Name)) continue;
                    ofMod[library.Name.Name] = library;
                    images[library.Name.Name] = image;
                }
                catch (Exception) { } // not a .NET library, or one that hides; reported when it is checked itself
            }
        }

        private AssemblyDefinition Game(string name)
        {
            lock (OfGame)
            {
                if (OfGame.TryGetValue(name, out AssemblyDefinition known)) return known;
                string file = name == "EasyModLoader" ? Path.Combine(Paths.Version, "EasyModLoader.dll") : Path.Combine(Paths.Managed, name + ".dll");
                AssemblyDefinition found = null;
                if (name.IndexOfAny(new[] { '/', '\\', ':' }) < 0 && File.Exists(file))
                    found = AssemblyDefinition.ReadAssembly(file, new ReaderParameters { AssemblyResolver = this, InMemory = true });
                return OfGame[name] = found;
            }
        }

        public bool IsOfMod(AssemblyDefinition assembly) => ofMod.ContainsValue(assembly);
        public bool IsOwn(string name) => Game(name) == null && ofMod.ContainsKey(name);
        public byte[] Image(string name) => images[name];

        /// <summary>A fresh copy of a library of the mod, or null.</summary>
        public ModuleDefinition Open(string name) =>
            images.TryGetValue(name, out byte[] image) ? ModuleDefinition.ReadModule(new MemoryStream(image), new ReaderParameters { AssemblyResolver = this, ReadingMode = ReadingMode.Immediate, InMemory = true }) : null;
        public bool Has(string name) => Game(name) != null || ofMod.ContainsKey(name);

        public AssemblyDefinition Resolve(AssemblyNameReference name) =>
            Game(name.Name) ?? (ofMod.TryGetValue(name.Name, out AssemblyDefinition own) ? own : throw new AssemblyResolutionException(name));

        public AssemblyDefinition Resolve(AssemblyNameReference name, ReaderParameters parameters) => Resolve(name);
        public void Dispose() { }
    }
}
