using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace EasyModLoader.Check
{
    /// <summary>
    /// Mods written for 1.27 and older use a few functions that the game has removed or changed since.
    /// Sends those calls to EasyModLoader.OldGame, which does what they used to do.
    /// </summary>
    internal sealed class OldCallRewriter : CSharpSyntaxRewriter
    {
        private static readonly Dictionary<string, HashSet<string>> Moved = new Dictionary<string, HashSet<string>>
        {
            { "CatalogBehaviour", new HashSet<string> { "PerformMod", "PerformBeforeSpawn", "PerformAfterSpawn" } },
            { "ContraptionSerialiser", new HashSet<string> { "SaveThumbnail" } }
        };

        public override SyntaxNode VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
        {
            var visited = (MemberAccessExpressionSyntax)base.VisitMemberAccessExpression(node);
            string owner = visited.Expression.ToString().Replace("global::", "").Trim();
            if (!Moved.TryGetValue(owner, out HashSet<string> names) || !names.Contains(visited.Name.Identifier.ValueText)) return visited;
            return visited.WithExpression(SyntaxFactory.ParseExpression("global::EasyModLoader.OldGame").WithTriviaFrom(visited.Expression));
        }

        /// <summary>new InputAction(key, secondary) has become new InputAction(name, category, key, secondary).</summary>
        public override SyntaxNode VisitObjectCreationExpression(ObjectCreationExpressionSyntax node)
        {
            var visited = (ObjectCreationExpressionSyntax)base.VisitObjectCreationExpression(node);
            if (visited.Type.ToString().Replace("global::", "").Trim() != "InputAction" || visited.ArgumentList == null) return visited;
            SeparatedSyntaxList<ArgumentSyntax> old = visited.ArgumentList.Arguments;
            if (old.Count == 0 || old.Count > 2 || old.Any(a => a.NameColon != null)) return visited;

            // Actions.Add("some id", new InputAction(...)): the id is the best name there is
            var outer = node.Parent as ArgumentSyntax;
            var first = (outer?.Parent as ArgumentListSyntax)?.Arguments[0].Expression as LiteralExpressionSyntax;
            string name = first != null && first.IsKind(SyntaxKind.StringLiteralExpression) ? first.Token.ValueText : "Mod key";
            ArgumentSyntax Argument(string text) => SyntaxFactory.Argument(SyntaxFactory.ParseExpression(text));
            var now = new List<ArgumentSyntax>
            {
                SyntaxFactory.Argument(SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(name))),
                Argument("global::ActionCategory.Modded")
            };
            now.AddRange(old);
            if (old.Count == 1) now.Add(Argument("global::UnityEngine.KeyCode.None"));
            return visited.WithArgumentList(visited.ArgumentList.WithArguments(SyntaxFactory.SeparatedList(now)));
        }
    }

    /// <summary>
    /// InputAction was a class and is a struct now, so "Actions[id].Key = k;" no longer compiles (CS1612).
    /// Rewrites the statements the compiler complained about: take the value out, change it, put it back.
    /// </summary>
    internal static class StructItems
    {
        public static List<SyntaxTree> Fix(List<SyntaxTree> trees, IEnumerable<Diagnostic> errors)
        {
            var places = errors.Where(e => e.Id == "CS1612" && e.Location.SourceTree != null).ToLookup(e => e.Location.SourceTree);
            int number = 0;
            return trees.Select(tree =>
            {
                SyntaxNode root = tree.GetRoot();
                var statements = places[tree]
                    .Select(e => root.FindNode(e.Location.SourceSpan).FirstAncestorOrSelf<ExpressionStatementSyntax>())
                    .Where(s => s != null && ItemOf(s) != null).Distinct().ToArray();
                if (statements.Length == 0) return tree;
                SyntaxNode changed = root.ReplaceNodes(statements, (_, s) => Rewrite(s, ItemOf(s), "ppgItem" + number++));
                return tree.WithRootAndOptions(changed, tree.Options);
            }).ToList();
        }

        /// <summary>The "x[i]" of "x[i].Member = value;".</summary>
        private static ElementAccessExpressionSyntax ItemOf(ExpressionStatementSyntax statement) =>
            ((statement.Expression as AssignmentExpressionSyntax)?.Left as MemberAccessExpressionSyntax)?.Expression as ElementAccessExpressionSyntax;

        private static StatementSyntax Rewrite(ExpressionStatementSyntax statement, ElementAccessExpressionSyntax item, string name)
        {
            string change = statement.ReplaceNode(item, SyntaxFactory.IdentifierName(name)).WithoutTrivia().ToFullString();
            string access = item.WithoutTrivia().ToFullString();
            return SyntaxFactory.ParseStatement("{ var " + name + " = " + access + "; " + change + " " + access + " = " + name + "; }")
                .WithTriviaFrom(statement);
        }
    }

    /// <summary>Types that newer C# needs and the game's libraries are too old to have.</summary>
    internal static class NewerCSharp
    {
        private static readonly Dictionary<string, string> Types = new Dictionary<string, string>
        {
            { "IsExternalInit", "static class IsExternalInit { }" },
            { "RequiredMemberAttribute", "sealed class RequiredMemberAttribute : Attribute { }" },
            { "CompilerFeatureRequiredAttribute", "sealed class CompilerFeatureRequiredAttribute : Attribute { public CompilerFeatureRequiredAttribute(string name) { } public bool IsOptional { get; set; } }" },
            { "CallerArgumentExpressionAttribute", "sealed class CallerArgumentExpressionAttribute : Attribute { public CallerArgumentExpressionAttribute(string name) { } }" },
            { "InterpolatedStringHandlerAttribute", "sealed class InterpolatedStringHandlerAttribute : Attribute { }" },
            { "CollectionBuilderAttribute", "sealed class CollectionBuilderAttribute : Attribute { public CollectionBuilderAttribute(Type type, string method) { } }" }
        };

        /// <summary>For list[^1], text[1..3] and records with required members.</summary>
        private const string Ranges = @"
            namespace System.Diagnostics.CodeAnalysis { internal sealed class SetsRequiredMembersAttribute : Attribute { } }
            namespace System {
                internal readonly struct Index {
                    private readonly int value;
                    public Index(int value, bool fromEnd = false) { this.value = fromEnd ? ~value : value; }
                    public int Value => value < 0 ? ~value : value;
                    public bool IsFromEnd => value < 0;
                    public int GetOffset(int length) => value < 0 ? length - ~value : value;
                    public static implicit operator Index(int value) => new Index(value);
                    public static Index Start => new Index(0);
                    public static Index End => new Index(0, true);
                }
                internal readonly struct Range {
                    public Index Start { get; }
                    public Index End { get; }
                    public Range(Index start, Index end) { Start = start; End = end; }
                    public static Range StartAt(Index start) => new Range(start, Index.End);
                    public static Range EndAt(Index end) => new Range(Index.Start, end);
                    public static Range All => new Range(Index.Start, Index.End);
                }
            }";

        public static string Source(IEnumerable<SyntaxTree> trees)
        {
            // Many mods bring such helpers along themselves; theirs win.
            string code = string.Join("\n", trees.Select(t => t.ToString()));
            return "using System; namespace System.Runtime.CompilerServices { " +
                string.Join(" ", Types.Where(t => !code.Contains(t.Key.Replace("Attribute", ""))).Select(t => "internal " + t.Value)) + " }" +
                (code.Contains("struct Index") || code.Contains("struct Range") || code.Contains("SetsRequiredMembersAttribute") ? "" : Ranges);
        }
    }
}
