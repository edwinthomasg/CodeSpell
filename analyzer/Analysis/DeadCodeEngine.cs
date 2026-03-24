// ============================================================
//  DeadCodeEngine.cs
//
//  ARCHITECTURE CHANGE in this version:
//  Removes SymbolFinder as the primary live-set mechanism and
//  replaces it with a pure syntax-walk + interface-expansion approach.
//
//  WHY:
//  SymbolFinder.FindReferencesAsync requires the symbol instance to
//  match a project in the solution snapshot. When solution and
//  compilation are obtained separately (even from the same workspace),
//  Roslyn can create different symbol instances that don't match,
//  causing FindReferencesAsync to return zero locations — making every
//  symbol appear dead regardless of its actual usage.
//
//  The syntax-walk approach is simpler, faster, and 100% reliable:
//  walk every syntax tree in the compilation, collect every symbol
//  referenced, and compare against declared symbols. No cross-object
//  identity issues possible because every symbol comes from the same
//  compilation instance.
//
//  PASS ORDER:
//  1. Collect all declared symbols (SymbolCollector per tree)
//  2. Collect all references + string literals (ReferenceCollector per tree)
//  3. Expand interface implementations (bridge concrete→interface gap)
//  4. Build safe-list (entry points, DI, Handles, reflection, etc.)
//  5. Apply dead-code rules per symbol kind
//  6. Import analysis (semantic namespace matching)
// ============================================================
using DeadCodeAnalyzer.Collectors;
using DeadCodeAnalyzer.Models;
using DeadCodeAnalyzer.SafeList;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.VisualBasic.Syntax;

namespace DeadCodeAnalyzer.Analysis;

public static class DeadCodeEngine
{
    public static async Task<DeadCodeReport> RunAsync(
        Solution    solution,     // kept for API compatibility, used only for logging
        Compilation compilation)
    {
        var report = new DeadCodeReport();

        // ── Pass 1 & 2: declarations + references ─────────────────────────
        Console.Error.WriteLine("[INFO] Pass 1: collecting symbols and references...");

        var merged         = new MergedCollections();
        var reflectionNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fieldAcc       = new Dictionary<IFieldSymbol, (bool W, bool R)>(
                                 SymbolEqualityComparer.Default);

        // usedSymbols: every symbol referenced anywhere in the project,
        // built purely from syntax-walk results. Guaranteed consistent
        // because all symbols come from the same compilation instance.
        var usedSymbols = new HashSet<ISymbol>(SymbolEqualityComparer.Default);

        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            var root  = tree.GetRoot();

            // Declarations
            var decl = new SymbolCollector(model);
            decl.Visit(root);
            merged.Absorb(decl);

            // References
            var refs = new ReferenceCollector(model);
            refs.Visit(root);
            foreach (var sym in refs.Used)           usedSymbols.Add(sym);
            foreach (var s   in refs.ReflectionNames) reflectionNames.Add(s);
            foreach (var (f, a) in refs.FieldAccess)
            {
                if (!fieldAcc.TryGetValue(f, out var ex))
                    fieldAcc[f] = a;
                else
                    fieldAcc[f] = (ex.W || a.W, ex.R || a.R);
            }
        }

        Console.Error.WriteLine(
            $"[INFO]   Declared: Methods={merged.Methods.Count} " +
            $"Classes={merged.Classes.Count} " +
            $"Fields={merged.Fields.Count}");
        Console.Error.WriteLine(
            $"[INFO]   Referenced symbols (syntax walk): {usedSymbols.Count}");

        // ── Pass 3: expand interface implementations ──────────────────────
        // When code calls _service.CreateOrder() via IOrderService interface,
        // GetSymbolInfo returns IOrderService.CreateOrder (the interface member).
        // The concrete OrderService.CreateOrder is NOT in usedSymbols yet.
        // This pass adds all concrete implementations of every interface member
        // that was referenced.
        Console.Error.WriteLine("[INFO] Pass 2: expanding interface implementations...");
        ExpandInterfaceImplementations(usedSymbols, compilation);
        Console.Error.WriteLine(
            $"[INFO]   Referenced symbols after expansion: {usedSymbols.Count}");

        // ── Pass 4: safe-list ─────────────────────────────────────────────
        Console.Error.WriteLine("[INFO] Pass 3: building safe-list...");
        var safe = SafeListBuilder.Build(
            compilation, compilation.SyntaxTrees, reflectionNames);
        Console.Error.WriteLine($"[INFO]   Safe-listed: {safe.Count}");

        // ── Pass 5: apply dead-code rules ─────────────────────────────────
        Console.Error.WriteLine("[INFO] Pass 4: applying rules...");

        ApplyTypeRules   (merged, usedSymbols, safe, report);
        ApplyMethodRules (merged, usedSymbols, safe, report);
        ApplyFieldRules  (merged, usedSymbols, safe, fieldAcc, report);
        ApplyMemberRules (merged, usedSymbols, safe, report);
        ApplyParamRules  (merged, usedSymbols, safe, report);
        ApplyLocalRules  (merged, usedSymbols, report);

        // ── Pass 6: import analysis ───────────────────────────────────────
        Console.Error.WriteLine("[INFO] Pass 5: import analysis...");
        ImportAnalyzer.Analyze(compilation, report);

        Console.Error.WriteLine(
            $"[INFO] Dead symbols found: {report.DeadCode.Count}");
        // kept async for API compatibility with callers that await this
        await Task.CompletedTask;
        return report;
    }

    // ── Interface implementation expansion ────────────────────────────────
    // For every interface method/property/event in usedSymbols, find all
    // concrete implementations across the compilation and add them too.
    private static void ExpandInterfaceImplementations(
        HashSet<ISymbol> usedSymbols,
        Compilation      compilation)
    {
        var allTypes = GetAllDeclaredTypes(compilation.GlobalNamespace).ToList();

        var ifaceMethods = usedSymbols
            .OfType<IMethodSymbol>()
            .Where(m => m.ContainingType?.TypeKind == TypeKind.Interface)
            .ToList();

        var ifaceProps = usedSymbols
            .OfType<IPropertySymbol>()
            .Where(p => p.ContainingType?.TypeKind == TypeKind.Interface)
            .ToList();

        var ifaceEvents = usedSymbols
            .OfType<IEventSymbol>()
            .Where(e => e.ContainingType?.TypeKind == TypeKind.Interface)
            .ToList();

        foreach (var type in allTypes)
        {
            if (type.TypeKind == TypeKind.Interface) continue;

            foreach (var ifaceMethod in ifaceMethods)
            {
                var impl = type.FindImplementationForInterfaceMember(ifaceMethod);
                if (impl != null) usedSymbols.Add(impl.OriginalDefinition);
            }
            foreach (var ifaceProp in ifaceProps)
            {
                var impl = type.FindImplementationForInterfaceMember(ifaceProp);
                if (impl != null) usedSymbols.Add(impl.OriginalDefinition);
            }
            foreach (var ifaceEvent in ifaceEvents)
            {
                var impl = type.FindImplementationForInterfaceMember(ifaceEvent);
                if (impl != null) usedSymbols.Add(impl.OriginalDefinition);
            }
        }
    }

    private static IEnumerable<INamedTypeSymbol> GetAllDeclaredTypes(
        INamespaceSymbol ns)
    {
        foreach (var t in ns.GetTypeMembers())
        {
            yield return t;
            foreach (var n in GetNestedTypes(t)) yield return n;
        }
        foreach (var child in ns.GetNamespaceMembers())
            foreach (var t in GetAllDeclaredTypes(child))
                yield return t;
    }

    private static IEnumerable<INamedTypeSymbol> GetNestedTypes(
        INamedTypeSymbol type)
    {
        foreach (var n in type.GetTypeMembers())
        {
            yield return n;
            foreach (var d in GetNestedTypes(n)) yield return d;
        }
    }

    // ── Is a symbol live? ─────────────────────────────────────────────────
    // A symbol is live if it appears in usedSymbols (syntax-walk result)
    // OR if it is in the safe-list (entry points, DI, reflection, etc.)
    private static bool IsLive(ISymbol symbol,
                                HashSet<ISymbol> usedSymbols,
                                HashSet<ISymbol> safe) =>
        usedSymbols.Contains(symbol.OriginalDefinition) ||
        safe.Contains(symbol.OriginalDefinition);

    // ── Rule implementations ──────────────────────────────────────────────

    private static void ApplyTypeRules(
        MergedCollections merged,
        HashSet<ISymbol>  used,
        HashSet<ISymbol>  safe,
        DeadCodeReport    report)
    {
        CheckTypes(merged.Classes,    "Class",     used, safe, report);
        CheckTypes(merged.Interfaces, "Interface", used, safe, report);
        CheckTypes(merged.Structures, "Structure", used, safe, report);
        CheckTypes(merged.Enums,      "Enum",      used, safe, report);
        CheckTypes(merged.Delegates,  "Delegate",  used, safe, report);
        CheckTypes(merged.Modules,    "Module",    used, safe, report);
    }

    private static void CheckTypes(
        IEnumerable<INamedTypeSymbol> symbols,
        string           kind,
        HashSet<ISymbol> used,
        HashSet<ISymbol> safe,
        DeadCodeReport   report)
    {
        foreach (var s in symbols)
        {
            if (IsLive(s, used, safe))        continue;
            if (s.GetAttributes().Length > 0) continue;

            // Module: only flag dead if ALL members are also dead
            if (s.TypeKind == TypeKind.Module)
            {
                bool anyMemberLive = s.GetMembers()
                    .Any(m => IsLive(m, used, safe));
                if (anyMemberLive) continue;
            }

            report.Add(MakeSym(kind, s, Confidence.High));
        }
    }

    private static void ApplyMethodRules(
        MergedCollections merged,
        HashSet<ISymbol>  used,
        HashSet<ISymbol>  safe,
        DeadCodeReport    report)
    {
        foreach (var m in merged.Methods)
        {
            if (IsLive(m, used, safe))  continue;
            if (IsCompilerGenerated(m)) continue;
            report.Add(MakeSym("Method", m, Confidence.High));
        }
    }

    private static void ApplyFieldRules(
        MergedCollections merged,
        HashSet<ISymbol>  used,
        HashSet<ISymbol>  safe,
        Dictionary<IFieldSymbol, (bool W, bool R)> fa,
        DeadCodeReport    report)
    {
        // Fully unreferenced fields
        foreach (var f in merged.Fields)
            if (!IsLive(f, used, safe))
                report.Add(MakeSym("Field", f, Confidence.High));

        // Write-only fields
        foreach (var f in merged.Fields)
        {
            if (!IsLive(f, used, safe))       continue; // already reported above
            if (!fa.TryGetValue(f, out var a)) continue;
            if (a.W && !a.R)
                report.Add(MakeSym("Field", f, Confidence.High,
                    detail: "write-only — assigned but never read"));
        }

        foreach (var c in merged.Constants)
            if (!IsLive(c, used, safe))
                report.Add(MakeSym("Constant", c, Confidence.High));

        foreach (var e in merged.EnumMembers)
            if (!IsLive(e, used, safe))
                report.Add(MakeSym("EnumMember", e, Confidence.High));
    }

    private static void ApplyMemberRules(
        MergedCollections merged,
        HashSet<ISymbol>  used,
        HashSet<ISymbol>  safe,
        DeadCodeReport    report)
    {
        foreach (var p in merged.Properties)
            if (!IsLive(p, used, safe))
                report.Add(MakeSym("Property", p, Confidence.High));

        foreach (var e in merged.Events)
            if (!IsLive(e, used, safe))
                report.Add(MakeSym("Event", e, Confidence.High));
    }

    // Parameters are tracked in merged.Params (collected by SymbolCollector).
    // ReferenceCollector.VisitIdentifierName marks every referenced symbol,
    // including parameters, so usedSymbols already contains all live params.
    // This avoids the previous O(n²) re-walk of every method's AST.
    private static void ApplyParamRules(
        MergedCollections merged,
        HashSet<ISymbol>  used,
        HashSet<ISymbol>  safe,
        DeadCodeReport    report)
    {
        foreach (var (method, param) in merged.Params)
        {
            // Skip params in safe-listed methods (entry points, overrides,
            // event handlers, constructors, abstract/interface members)
            if (safe.Contains(method.OriginalDefinition)) continue;
            if (used.Contains(param.OriginalDefinition))  continue;

            report.Add(new DeadSymbol("Parameter",
                $"{param.Name} (in {method.Name})",
                GetFile(method), GetLine(method), Confidence.High));
        }
    }

    private static void ApplyLocalRules(
        MergedCollections merged,
        HashSet<ISymbol>  used,
        DeadCodeReport    report)
    {
        // Locals must use the syntax-walk used set — SymbolFinder doesn't track them
        foreach (var (method, local) in merged.Locals)
            if (!used.Contains(local.OriginalDefinition))
                report.Add(new DeadSymbol(
                    "LocalVariable",
                    $"{local.Name} (in {method.Name})",
                    GetFile(method), GetLine(local), Confidence.High));
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    private static readonly SymbolDisplayFormat MinFmt =
        SymbolDisplayFormat.MinimallyQualifiedFormat;

    private static DeadSymbol MakeSym(
        string     kind, ISymbol s, Confidence c,
        string?    detail = null, string? calledBy = null) =>
        new(kind, s.ToDisplayString(MinFmt),
            GetFile(s), GetLine(s), c, detail, calledBy);

    private static string GetFile(ISymbol s) =>
        Path.GetFileName(
            s.Locations.FirstOrDefault()?.SourceTree?.FilePath ?? "unknown");

    private static int GetLine(ISymbol s) =>
        (s.Locations.FirstOrDefault()
          ?.GetLineSpan().StartLinePosition.Line ?? -1) + 1;

    private static bool IsCompilerGenerated(ISymbol s) =>
        s.GetAttributes().Any(a =>
            a.AttributeClass?.Name
                is "CompilerGeneratedAttribute"
                or "DebuggerNonUserCodeAttribute");
}

// ── Merged collections ────────────────────────────────────────────────────────

internal sealed class MergedCollections
{
    public readonly HashSet<INamedTypeSymbol> Classes    = new(SymbolEqualityComparer.Default);
    public readonly HashSet<INamedTypeSymbol> Interfaces = new(SymbolEqualityComparer.Default);
    public readonly HashSet<INamedTypeSymbol> Structures = new(SymbolEqualityComparer.Default);
    public readonly HashSet<INamedTypeSymbol> Enums      = new(SymbolEqualityComparer.Default);
    public readonly HashSet<INamedTypeSymbol> Delegates  = new(SymbolEqualityComparer.Default);
    public readonly HashSet<INamedTypeSymbol> Modules    = new(SymbolEqualityComparer.Default);
    public readonly HashSet<IMethodSymbol>    Methods    = new(SymbolEqualityComparer.Default);
    public readonly HashSet<IPropertySymbol>  Properties = new(SymbolEqualityComparer.Default);
    public readonly HashSet<IFieldSymbol>     Fields     = new(SymbolEqualityComparer.Default);
    public readonly HashSet<IFieldSymbol>     Constants  = new(SymbolEqualityComparer.Default);
    public readonly HashSet<IFieldSymbol>     EnumMembers= new(SymbolEqualityComparer.Default);
    public readonly HashSet<IEventSymbol>     Events     = new(SymbolEqualityComparer.Default);
    public readonly List<(IMethodSymbol M, ILocalSymbol L)> Locals = new();
    public readonly List<(IMethodSymbol M, IParameterSymbol P)> Params = new();

    public void Absorb(SymbolCollector s)
    {
        foreach (var x in s.Classes)     Classes.Add(x);
        foreach (var x in s.Interfaces)  Interfaces.Add(x);
        foreach (var x in s.Structures)  Structures.Add(x);
        foreach (var x in s.Enums)       Enums.Add(x);
        foreach (var x in s.Delegates)   Delegates.Add(x);
        foreach (var x in s.Modules)     Modules.Add(x);
        foreach (var x in s.Methods)     Methods.Add(x);
        foreach (var x in s.Properties)  Properties.Add(x);
        foreach (var x in s.Fields)      Fields.Add(x);
        foreach (var x in s.Constants)   Constants.Add(x);
        foreach (var x in s.EnumMembers) EnumMembers.Add(x);
        foreach (var x in s.Events)      Events.Add(x);
        Locals.AddRange(s.Locals);
        Params.AddRange(s.Params);
    }
}

internal sealed class ConsoleProgress : IProgress<string>
{
    public void Report(string value) =>
        Console.Error.WriteLine($"[INFO] {value}");
}
