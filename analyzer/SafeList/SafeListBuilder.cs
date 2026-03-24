// ============================================================
//  SafeListBuilder.cs
//  Builds the set of symbols that must NEVER be flagged dead.
//
//  FIXES vs previous version:
//   - Handles clause walks to MethodBlock (not MethodStatement)
//     so handler symbol is always correctly resolved
//   - DI detection handles both generic type args AND GetType() forms
//   - Serialization/model types safe-listed by namespace convention
//   - Custom attribute types (Inherits Attribute) always safe-listed
//   - Operator overloads, property/event accessors auto-safe-listed
//   - Partial method declarations safe-listed
//   - Generic type constraints mark constraint types live
//   - Post-process cascades base types and interface contracts
//   - StringLiterals is now HashSet<string> (no ISymbol wrapper)
// ============================================================
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.VisualBasic;
using Microsoft.CodeAnalysis.VisualBasic.Syntax;

namespace DeadCodeAnalyzer.SafeList;

public static class SafeListBuilder
{
    // Namespace segments where all types are conservatively safe-listed
    // (serialization models, EF entities, DTOs, view models, etc.)
    private static readonly HashSet<string> ModelNamespaceSegments =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "Models", "Model", "Entities", "Entity",
            "DTOs", "DTO", "Dto", "Dtos",
            "ViewModels", "ViewModel",
            "Requests", "Responses", "Contracts",
            "Domain", "Core"
        };

    // DI registration method names
    private static readonly HashSet<string> DiMethods =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "AddScoped", "AddTransient", "AddSingleton",
            "AddHostedService", "AddDbContext", "AddDbContextPool",
            "Register", "RegisterType", "RegisterInstance",
            "Bind", "BindToConstant", "As",
            "AddMvc", "AddControllers", "AddRazorPages",
            "AddSignalR", "AddGrpc", "TryAddScoped",
            "TryAddTransient", "TryAddSingleton"
        };

    // Known framework lifecycle entry-point names
    private static readonly HashSet<string> EntryPoints =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "Main",
            "Configure", "ConfigureServices", "ConfigureApp",
            "Application_Start", "Application_End",
            "Application_BeginRequest", "Application_EndRequest",
            "Application_Error", "Application_AuthenticateRequest",
            "Application_AuthorizeRequest",
            "Session_Start", "Session_End",
            "InitializeComponent", "Dispose",
            "OnLoad", "OnFormClosing", "OnFormClosed",
            "OnActivated", "OnDeactivate",
            "Finalize", "GetHashCode", "ToString", "Equals",
            "CompareTo", "GetEnumerator", "MoveNext", "Reset",
            "GetObjectData",
            "OnDeserialized", "OnDeserializing",
            "OnSerialized",   "OnSerializing",
            "Up", "Down", "Seed"   // EF Core migrations
        };

    // Attribute names that mean "runtime-invoked; do not flag dead"
    private static readonly HashSet<string> LiveAttributeNames =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // ASP.NET MVC / Web API
            "HttpGet", "HttpPost", "HttpPut", "HttpDelete",
            "HttpPatch", "HttpHead", "HttpOptions",
            "Route", "ApiController", "Controller",
            "NonAction", "ActionName", "Area",
            // Filters / Auth
            "Authorize", "AllowAnonymous",
            "TypeFilter", "ServiceFilter", "ActionFilter",
            // Serialization
            "DataContract", "DataMember",
            "XmlRoot", "XmlElement", "XmlAttribute", "XmlIgnore",
            "JsonProperty", "JsonIgnore", "JsonConverter",
            "JsonPropertyName",
            // DI / IoC
            "Inject", "Import", "Export",
            // Testing
            "Test", "TestMethod", "Fact", "Theory",
            "TestFixture", "SetUp", "TearDown",
            "ClassInitialize", "ClassCleanup",
            "TestInitialize", "TestCleanup",
            "OneTimeSetUp", "OneTimeTearDown",
            // EF / Database
            "Key", "Required", "ForeignKey", "Index",
            "DatabaseGenerated", "NotMapped", "Column", "Table",
            // Misc runtime
            "Obsolete", "Conditional", "DllImport",
            "MarshalAs", "ComVisible", "Guid",
            "STAThread", "MTAThread",
            "DebuggerStepThrough", "GeneratedCode"
        };

    public static HashSet<ISymbol> Build(
        Compilation             compilation,
        IEnumerable<SyntaxTree> trees,
        HashSet<string>         reflectionNames)
    {
        var safe = new HashSet<ISymbol>(SymbolEqualityComparer.Default);

        foreach (var tree in trees)
        {
            var model = compilation.GetSemanticModel(tree);
            var root  = tree.GetRoot();

            foreach (var node in root.DescendantNodes())
                ProcessNode(node, model, reflectionNames, safe);
        }

        // Post-pass: cascade to base types and all implemented interfaces
        foreach (var sym in safe.ToList())
        {
            if (sym is INamedTypeSymbol named)
            {
                if (named.BaseType != null)
                    safe.Add(named.BaseType.OriginalDefinition);
                foreach (var iface in named.AllInterfaces)
                    safe.Add(iface.OriginalDefinition);
            }
        }

        return safe;
    }

    // ── Per-node rules ────────────────────────────────────────────────────

    private static void ProcessNode(
        SyntaxNode       node,
        SemanticModel    model,
        HashSet<string>  reflectionNames,
        HashSet<ISymbol> safe)
    {
        switch (node)
        {
            // ── Method blocks ─────────────────────────────────────────────
            case MethodBlockSyntax mb:
            {
                var sym = model.GetDeclaredSymbol(mb) as IMethodSymbol;
                if (sym != null) CheckMethod(sym, reflectionNames, safe);
                break;
            }

            // ── Standalone method declarations (interface / MustOverride) ─
            case MethodStatementSyntax ms when ms.Parent is not MethodBlockSyntax:
            {
                var sym = model.GetDeclaredSymbol(ms) as IMethodSymbol;
                if (sym != null) CheckMethod(sym, reflectionNames, safe);
                break;
            }

            // ── Constructor ───────────────────────────────────────────────
            case ConstructorBlockSyntax cb:
            {
                var sym = model.GetDeclaredSymbol(cb) as IMethodSymbol;
                if (sym != null) safe.Add(sym.OriginalDefinition);
                break;
            }

            // ── Handles clause → safe-list event + handler ────────────────
            // FIX: walk to MethodBlock (not MethodStatement)
            case HandlesClauseItemSyntax hci:
            {
                var eventSym = model.GetSymbolInfo(hci.EventMember).Symbol;
                if (eventSym != null) safe.Add(eventSym.OriginalDefinition);

                var methodBlock = hci.Ancestors()
                    .OfType<MethodBlockSyntax>()
                    .FirstOrDefault();
                if (methodBlock != null)
                {
                    var handler = model.GetDeclaredSymbol(methodBlock)
                                  as IMethodSymbol;
                    if (handler != null) safe.Add(handler.OriginalDefinition);
                }
                break;
            }

            // ── AddHandler / RemoveHandler ────────────────────────────────
            case AddRemoveHandlerStatementSyntax arh:
            {
                var ev  = model.GetSymbolInfo(arh.EventExpression).Symbol;
                var hdl = model.GetSymbolInfo(arh.DelegateExpression).Symbol;
                if (ev  != null) safe.Add(ev.OriginalDefinition);
                if (hdl != null) safe.Add(hdl.OriginalDefinition);
                break;
            }

            // ── DI registration ───────────────────────────────────────────
            // FIX: handles both AddScoped(Of IFoo, FooImpl)() generic form
            // AND services.AddScoped(GetType(IFoo), GetType(FooImpl)) form
            case InvocationExpressionSyntax inv:
            {
                var invSym = model.GetSymbolInfo(inv).Symbol as IMethodSymbol;
                if (invSym == null || !DiMethods.Contains(invSym.Name)) break;

                // Form 1: generic type arguments
                foreach (var typeArg in invSym.TypeArguments)
                    safe.Add(typeArg.OriginalDefinition);

                // Form 2: GetType(T) arguments
                foreach (var arg in inv.ArgumentList.Arguments
                                       .OfType<SimpleArgumentSyntax>())
                {
                    if (arg.Expression is GetTypeExpressionSyntax gt)
                    {
                        var t = model.GetTypeInfo(gt.Type).Type;
                        if (t != null) safe.Add(t.OriginalDefinition);
                    }
                }
                break;
            }

            // ── Module declarations ───────────────────────────────────────
            // FIX 6: A Module containing Main (or any entry point) must be
            // safe-listed as a TYPE, not just the Main method inside it.
            // Without this, "Module Program" is flagged as an unused type
            // even though its Main method is the application entry point.
            case ModuleBlockSyntax modBlock:
            {
                var sym = model.GetDeclaredSymbol(modBlock) as INamedTypeSymbol;
                if (sym == null) break;
                if (HasLiveAttribute(sym)) { safe.Add(sym.OriginalDefinition); break; }

                bool hasEntryPoint = modBlock.Members
                    .OfType<MethodBlockSyntax>()
                    .Select(mb => model.GetDeclaredSymbol(mb) as IMethodSymbol)
                    .Any(m => m != null && EntryPoints.Contains(m.Name));

                if (hasEntryPoint)
                    safe.Add(sym.OriginalDefinition);
                break;
            }

            // ── Class declarations ────────────────────────────────────────
            case ClassBlockSyntax cb2:
            {
                var sym = model.GetDeclaredSymbol(cb2) as INamedTypeSymbol;
                if (sym == null) break;
                if (HasLiveAttribute(sym))        safe.Add(sym.OriginalDefinition);
                if (IsSerializationModel(sym))    safe.Add(sym.OriginalDefinition);
                if (IsCustomAttributeType(sym))   safe.Add(sym.OriginalDefinition);
                break;
            }

            // ── Inheritance / implementation ──────────────────────────────
            case InheritsStatementSyntax inh:
                foreach (var t in inh.Types)
                {
                    var s = model.GetSymbolInfo(t).Symbol;
                    if (s != null) safe.Add(s.OriginalDefinition);
                }
                break;

            case ImplementsStatementSyntax impl:
                foreach (var t in impl.Types)
                {
                    var s = model.GetSymbolInfo(t).Symbol;
                    if (s != null) safe.Add(s.OriginalDefinition);
                }
                break;

            // ── Generic type constraints ──────────────────────────────────
            case TypeConstraintSyntax tc:
            {
                var t = model.GetTypeInfo(tc.Type).Type;
                if (t != null) safe.Add(t.OriginalDefinition);
                break;
            }

            // ── Partial method declarations ───────────────────────────────
            case MethodStatementSyntax partialMs
                when partialMs.Modifiers.Any(m => m.IsKind(SyntaxKind.PartialKeyword)):
            {
                var sym = model.GetDeclaredSymbol(partialMs) as IMethodSymbol;
                if (sym != null) safe.Add(sym.OriginalDefinition);
                break;
            }
        }
    }

    // ── Method safe-list logic ────────────────────────────────────────────

    private static void CheckMethod(
        IMethodSymbol    sym,
        HashSet<string>  reflectionNames,
        HashSet<ISymbol> safe)
    {
        // Entry points / framework lifecycle
        // FIX 6b: also safe-list the containing Module/Class so the type
        // itself is never flagged dead just because it has no instantiation.
        if (EntryPoints.Contains(sym.Name))
        {
            safe.Add(sym.OriginalDefinition);
            if (sym.ContainingType != null)
                safe.Add(sym.ContainingType.OriginalDefinition);
            return;
        }

        // Any live attribute
        if (HasLiveAttribute(sym))
        { safe.Add(sym.OriginalDefinition); return; }

        // Override / virtual (could be called via base reference)
        if (sym.IsOverride || sym.IsVirtual)
        { safe.Add(sym.OriginalDefinition); return; }

        // Abstract / MustOverride (the implementation IS the call target)
        if (sym.IsAbstract)
        { safe.Add(sym.OriginalDefinition); return; }

        // NOTE: Interface implementations are intentionally NOT safe-listed here.
        // For a singleton project, an interface implementation that is never called
        // is dead code — even if it formally satisfies an interface contract.
        // Liveness of implementations is handled in DeadCodeEngine by
        // ExpandInterfaceImplementations(), which only marks an implementation
        // live when the corresponding interface method is actually called.
        //
        // Old code had:
        //   if (sym.ExplicitInterfaceImplementations.Length > 0) safe.Add(...)
        //   if (IsInterfaceImpl(sym)) safe.Add(...)
        // These caused every interface implementation (e.g. CancelOrder) to be
        // safe-listed even when never invoked — wrong for singleton analysis.

        // Compiler-generated (state machines, closures, etc.)
        if (IsCompilerGenerated(sym))
        { safe.Add(sym.OriginalDefinition); return; }

        // Reflection candidate: name was passed to a known reflection API
        // (GetMethod, GetProperty, CallByName, etc.) — targeted detection only.
        if (reflectionNames.Contains(sym.Name))
        { safe.Add(sym.OriginalDefinition); return; }

        // Operator overloads — called implicitly by runtime
        if (sym.MethodKind is MethodKind.UserDefinedOperator
                           or MethodKind.Conversion)
        { safe.Add(sym.OriginalDefinition); return; }

        // Property / event accessors — liveness comes from the owning symbol
        if (sym.MethodKind is MethodKind.PropertyGet
                           or MethodKind.PropertySet
                           or MethodKind.EventAdd
                           or MethodKind.EventRemove
                           or MethodKind.EventRaise)
        { safe.Add(sym.OriginalDefinition); return; }
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    private static bool HasLiveAttribute(ISymbol sym) =>
        sym.GetAttributes().Any(a =>
            LiveAttributeNames.Contains(a.AttributeClass?.Name ?? string.Empty));

    private static bool IsCompilerGenerated(ISymbol s) =>
        s.GetAttributes().Any(a =>
            a.AttributeClass?.Name
                is "CompilerGeneratedAttribute"
                or "DebuggerNonUserCodeAttribute");

    // IsInterfaceImpl was removed — interface implementations are handled
    // by ExpandInterfaceImplementations in DeadCodeEngine, which only marks
    // an implementation live when the corresponding interface method is called.

    private static bool IsCustomAttributeType(INamedTypeSymbol type)
    {
        var current = type.BaseType;
        while (current != null)
        {
            if (current.Name == "Attribute") return true;
            current = current.BaseType;
        }
        return false;
    }

    private static bool IsSerializationModel(INamedTypeSymbol type)
    {
        if (type.TypeKind != TypeKind.Class) return false;

        // Check if any namespace segment matches a known model namespace
        var ns = type.ContainingNamespace;
        while (ns != null && !ns.IsGlobalNamespace)
        {
            if (ModelNamespaceSegments.Contains(ns.Name)) return true;
            ns = ns.ContainingNamespace;
        }

        // For classes outside model namespaces, only protect if there is an
        // EXPLICIT public parameterless constructor — the deliberate DTO/
        // serialization pattern (e.g. Public Sub New()).  A compiler-generated
        // implicit constructor does NOT qualify; that would safe-list every
        // simple class that happens to have no constructors (e.g. OrphanClass).
        return type.InstanceConstructors.Any(c =>
            c.Parameters.Length == 0 &&
            c.DeclaredAccessibility == Accessibility.Public &&
            !c.IsImplicitlyDeclared);
    }
}
