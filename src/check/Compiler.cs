using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;

namespace EasyModLoader.Check
{
    /// <summary>Turns the scripts of a mod into an assembly, with Microsoft's own C# compiler.</summary>
    internal static class Compiler
    {
        private static readonly Dictionary<string, MetadataReference> References = new Dictionary<string, MetadataReference>();

        public static byte[] Compile(CheckJob job, CheckResult result)
        {
            // The newest C# gives a few words a new meaning. Code that trips over that gets a second try with the old rules.
            var problems = new List<string>();
            byte[] image = Compile(job, LanguageVersion.Latest, problems) ?? Compile(job, LanguageVersion.CSharp9, null);
            if (image == null) result.Errors = problems.ToArray();
            return image;
        }

        private static byte[] Compile(CheckJob job, LanguageVersion version, List<string> problems)
        {
            var parse = new CSharpParseOptions(version, DocumentationMode.None);
            var trees = new List<SyntaxTree>();
            foreach (string path in job.Sources)
            {
                string shown = path.StartsWith(job.Folder) ? path.Substring(job.Folder.Length).TrimStart('/', '\\') : Path.GetFileName(path);
                SyntaxTree tree = CSharpSyntaxTree.ParseText(SourceText.From(File.ReadAllText(path), Encoding.UTF8), parse, shown);
                trees.Add(tree.WithRootAndOptions(new OldCallRewriter().Visit(tree.GetRoot()), parse));
            }
            trees.Add(CSharpSyntaxTree.ParseText(NewerCSharp.Source(trees), parse));

            var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release, allowUnsafe: false, concurrentBuild: true);
            MetadataReference[] references = job.References.Select(Reference).Concat(OwnLibraries(job)).ToArray();
            using (var image = new MemoryStream())
            {
                EmitResult emit = CSharpCompilation.Create(job.Name, trees, references, options).Emit(image);
                if (!emit.Success && emit.Diagnostics.Any(d => d.Id == "CS1612"))
                {
                    image.SetLength(0);
                    emit = CSharpCompilation.Create(job.Name, StructItems.Fix(trees, emit.Diagnostics), references, options).Emit(image);
                }
                if (emit.Success) return image.ToArray();
                problems?.AddRange(emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(40).Select(Describe));
                return null;
            }
        }

        private static MetadataReference Reference(string file)
        {
            lock (References)
            {
                if (!References.TryGetValue(file, out MetadataReference known)) References[file] = known = MetadataReference.CreateFromImage(File.ReadAllBytes(file));
                return known;
            }
        }

        /// <summary>Scripts may use the libraries that lie next to them.</summary>
        private static IEnumerable<MetadataReference> OwnLibraries(CheckJob job)
        {
            var game = new HashSet<string>(job.References.Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);
            foreach (string file in job.Libraries.GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).Where(f => !game.Contains(Path.GetFileName(f))))
            {
                MetadataReference library = null;
                try
                {
                    byte[] image = File.ReadAllBytes(file);
                    using (var pe = new System.Reflection.PortableExecutable.PEReader(new MemoryStream(image)))
                        if (pe.HasMetadata) library = MetadataReference.CreateFromImage(image);
                }
                catch (Exception) { } // not a .NET library
                if (library != null) yield return library;
            }
        }

        private static string Describe(Diagnostic problem)
        {
            FileLinePositionSpan span = problem.Location.GetLineSpan();
            string where = span.IsValid ? span.Path + ":" + (span.StartLinePosition.Line + 1) + " " : "";
            return (where + problem.Id + " " + problem.GetMessage()).Replace('\n', ' ').Replace('\r', ' ');
        }
    }
}
