// ============================================================
//  ImportAnalyzer.cs
//  Detects dead Import statements using the Roslyn SemanticModel.
//
//  Rule:
//    "Import X.Y.Z" is DEAD if no symbol used in the file was
//    declared inside namespace X.Y.Z or any sub-namespace of it
//    that X.Y.Z transitively contains.
//
//  Examples:
//    Import System.Text      → dead if StringBuilder etc. not used
//    Import System           → LIVE if Console.WriteLine is called,
//                              because Console lives in System.* and
//                              System is an ancestor of System.Console
//    Import MyAlias = Foo    → dead if alias identifier never resolved
// ============================================================
using DeadCodeAnalyzer.Models;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.VisualBasic.Syntax;

namespace DeadCodeAnalyzer.Analysis;

public static class ImportAnalyzer
{
    public static void Analyze(Compilation compilation, DeadCodeReport report)
    {
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model    = compilation.GetSemanticModel(tree);
            var root     = tree.GetRoot();
            var fileName = Path.GetFileName(tree.FilePath);

            // FIX 8: Skip auto-generated MSBuild files — these are emitted by
            // the SDK and always contain imports that look unused to static
            // analysis. They are not user code and must not appear in the report.
            if (fileName.EndsWith(".AssemblyAttributes.vb",
                    StringComparison.OrdinalIgnoreCase) ||
                fileName.EndsWith(".AssemblyInfo.vb",
                    StringComparison.OrdinalIgnoreCase) ||
                fileName.StartsWith("TemporaryGeneratedFile",
                    StringComparison.OrdinalIgnoreCase))
                continue;

            // Build the set of every namespace symbol that is referenced
            // (directly or as an ancestor) by any symbol used in this file
            var usedNamespaces = CollectUsedNamespaces(root, model); // HashSet<string>

            foreach (var stmt in root.DescendantNodes()
                                     .OfType<ImportsStatementSyntax>())
            {
                foreach (var clause in stmt.ImportsClauses)
                {
                    var line = clause.GetLocation()
                                     .GetLineSpan()
                                     .StartLinePosition.Line + 1;

                    switch (clause)
                    {
                        // ── Plain import: Import System.Text ──────────────
                        case SimpleImportsClauseSyntax plain when plain.Alias == null:
                        {
                            var nsSymbol =
                                model.GetSymbolInfo(plain.Name).Symbol
                                as INamespaceSymbol;

                            if (nsSymbol == null) break; // unresolved — skip safely

                            bool live = IsNamespaceOrAncestorUsed(
                                            nsSymbol, usedNamespaces);
                            if (!live)
                                report.Add(new DeadSymbol(
                                    "Import",
                                    plain.Name.ToString(),
                                    fileName, line,
                                    Confidence.High,
                                    Detail: "namespace not referenced in this file"));
                            break;
                        }

                        // ── Aliased import: Import Alias = Some.Type ──────
                        case SimpleImportsClauseSyntax aliased
                            when aliased.Alias != null:
                        {
                            var aliasName = aliased.Alias!.Identifier.Text;
                            var target    = model.GetSymbolInfo(aliased.Name).Symbol;

                            bool aliasUsed = root.DescendantNodes()
                                .OfType<IdentifierNameSyntax>()
                                .Any(id =>
                                    id.Identifier.Text == aliasName
                                    && SymbolEqualityComparer.Default.Equals(
                                        model.GetSymbolInfo(id).Symbol
                                             ?.OriginalDefinition,
                                        target?.OriginalDefinition));

                            if (!aliasUsed)
                                report.Add(new DeadSymbol(
                                    "Import",
                                    $"{aliasName} = {aliased.Name}",
                                    fileName, line,
                                    Confidence.High,
                                    Detail: "alias never used in this file"));
                            break;
                        }
                    }
                }
            }
        }
    }

    // ── Collect every namespace name referenced in the file ──────────────
    // Returns fully-qualified namespace names (e.g. "System.Reflection").
    //
    // WHY strings instead of INamespaceSymbol:
    //   Namespace symbols obtained from an import clause (source-level) and
    //   from a type's ContainingNamespace (metadata-level) can be different
    //   Roslyn objects for the same namespace.  SymbolEqualityComparer.Default
    //   may return false for them, causing false "dead import" reports even when
    //   the namespace IS used (e.g. Imports System.Reflection + Dim x As MethodInfo).
    //   String comparison is stable across source/metadata symbol origins.
    private static HashSet<string> CollectUsedNamespaces(
        SyntaxNode    root,
        SemanticModel model)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);

        foreach (var node in root.DescendantNodes())
        {
            ISymbol? sym = null;

            if      (node is IdentifierNameSyntax         id)
                sym = model.GetSymbolInfo(id).Symbol;
            else if (node is MemberAccessExpressionSyntax ma)
                sym = model.GetSymbolInfo(ma).Symbol;
            else if (node is InvocationExpressionSyntax   inv)
                sym = model.GetSymbolInfo(inv).Symbol;
            else if (node is ObjectCreationExpressionSyntax oc)
                sym = model.GetSymbolInfo(oc).Symbol;
            else if (node is SimpleAsClauseSyntax          sa)
                sym = model.GetTypeInfo(sa.Type).Type;

            if (sym == null) continue;

            // Walk up the full namespace chain and record every ancestor name.
            // e.g. System.Collections.Generic.List →
            //      adds "System.Collections.Generic", "System.Collections", "System"
            var ns = sym.ContainingNamespace;
            while (ns != null && !ns.IsGlobalNamespace)
            {
                result.Add(FullNamespaceName(ns));
                ns = ns.ContainingNamespace;
            }
        }

        return result;
    }

    // ── Check whether 'ns' or any of its descendants is in the used set ───
    // Returns true if:
    //   (a) the exact namespace name is in usedNames, OR
    //   (b) any name in usedNames starts with "{ns}." meaning ns is an ancestor
    //       of something that was used (e.g. Import System → live if
    //       System.Console is used)
    private static bool IsNamespaceOrAncestorUsed(
        INamespaceSymbol ns,
        HashSet<string>  usedNames)
    {
        var nsName = FullNamespaceName(ns);

        // Direct hit: the exact namespace was used
        if (usedNames.Contains(nsName)) return true;

        // Ancestor hit: a sub-namespace of ns was used
        // (e.g. Import System is live when System.Text is in usedNames)
        foreach (var used in usedNames)
        {
            if (used.StartsWith(nsName + ".", StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    // ── Build fully-qualified namespace name from a symbol ────────────────
    private static string FullNamespaceName(INamespaceSymbol ns)
    {
        var parts = new Stack<string>();
        var cur   = ns;
        while (cur != null && !cur.IsGlobalNamespace)
        {
            parts.Push(cur.Name);
            cur = cur.ContainingNamespace;
        }
        return string.Join(".", parts);
    }
}
