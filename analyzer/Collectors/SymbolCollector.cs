// ============================================================
//  SymbolCollector.cs
//  Single-pass VB syntax walker that harvests every declared
//  symbol and every string literal from one SyntaxTree.
// ============================================================
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.VisualBasic;
using Microsoft.CodeAnalysis.VisualBasic.Syntax;

namespace DeadCodeAnalyzer.Collectors;

public sealed class SymbolCollector : VisualBasicSyntaxWalker
{
    private readonly SemanticModel _model;

    // ── Type declarations ─────────────────────────────────────────────────
    public readonly HashSet<INamedTypeSymbol> Classes
        = new(SymbolEqualityComparer.Default);
    public readonly HashSet<INamedTypeSymbol> Interfaces
        = new(SymbolEqualityComparer.Default);
    public readonly HashSet<INamedTypeSymbol> Structures
        = new(SymbolEqualityComparer.Default);
    public readonly HashSet<INamedTypeSymbol> Enums
        = new(SymbolEqualityComparer.Default);
    public readonly HashSet<INamedTypeSymbol> Delegates
        = new(SymbolEqualityComparer.Default);
    public readonly HashSet<INamedTypeSymbol> Modules
        = new(SymbolEqualityComparer.Default);

    // ── Member declarations ───────────────────────────────────────────────
    public readonly HashSet<IMethodSymbol>   Methods
        = new(SymbolEqualityComparer.Default);
    public readonly HashSet<IPropertySymbol> Properties
        = new(SymbolEqualityComparer.Default);
    public readonly HashSet<IFieldSymbol>    Fields
        = new(SymbolEqualityComparer.Default);
    public readonly HashSet<IFieldSymbol>    Constants
        = new(SymbolEqualityComparer.Default);
    public readonly HashSet<IFieldSymbol>    EnumMembers
        = new(SymbolEqualityComparer.Default);
    public readonly HashSet<IEventSymbol>    Events
        = new(SymbolEqualityComparer.Default);

    // ── Scope-local ───────────────────────────────────────────────────────
    public readonly List<(IMethodSymbol Method, IParameterSymbol Param)> Params
        = new();
    public readonly List<(IMethodSymbol Method, ILocalSymbol Local)> Locals
        = new();

    // ── Property accessor shape ───────────────────────────────────────────
    public readonly Dictionary<IPropertySymbol, (bool HasGet, bool HasSet)>
        PropertyAccessors = new(SymbolEqualityComparer.Default);

    public SymbolCollector(SemanticModel model)
        : base(SyntaxWalkerDepth.Node)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
    }

    // ── Type declarations ─────────────────────────────────────────────────

    public override void VisitClassBlock(ClassBlockSyntax node)
    {
        if (_model.GetDeclaredSymbol(node) is INamedTypeSymbol s) Classes.Add(s);
        base.VisitClassBlock(node);
    }

    public override void VisitInterfaceBlock(InterfaceBlockSyntax node)
    {
        if (_model.GetDeclaredSymbol(node) is INamedTypeSymbol s) Interfaces.Add(s);
        base.VisitInterfaceBlock(node);
    }

    public override void VisitStructureBlock(StructureBlockSyntax node)
    {
        if (_model.GetDeclaredSymbol(node) is INamedTypeSymbol s) Structures.Add(s);
        base.VisitStructureBlock(node);
    }

    public override void VisitEnumBlock(EnumBlockSyntax node)
    {
        if (_model.GetDeclaredSymbol(node) is INamedTypeSymbol s) Enums.Add(s);
        base.VisitEnumBlock(node);
    }

    public override void VisitDelegateStatement(DelegateStatementSyntax node)
    {
        if (_model.GetDeclaredSymbol(node) is INamedTypeSymbol s) Delegates.Add(s);
        base.VisitDelegateStatement(node);
    }

    public override void VisitModuleBlock(ModuleBlockSyntax node)
    {
        if (_model.GetDeclaredSymbol(node) is INamedTypeSymbol s) Modules.Add(s);
        base.VisitModuleBlock(node);
    }

    // ── Method declarations ───────────────────────────────────────────────

    public override void VisitMethodBlock(MethodBlockSyntax node)
    {
        if (_model.GetDeclaredSymbol(node) is IMethodSymbol m)
        {
            Methods.Add(m);
            foreach (var p in m.Parameters) Params.Add((m, p));
        }
        base.VisitMethodBlock(node);
    }

    // Interface members / MustOverride have a statement but no block
    public override void VisitMethodStatement(MethodStatementSyntax node)
    {
        if (node.Parent is not MethodBlockSyntax)
            if (_model.GetDeclaredSymbol(node) is IMethodSymbol m)
            {
                Methods.Add(m);
                foreach (var p in m.Parameters) Params.Add((m, p));
            }
        base.VisitMethodStatement(node);
    }

    public override void VisitConstructorBlock(ConstructorBlockSyntax node)
    {
        if (_model.GetDeclaredSymbol(node) is IMethodSymbol m)
        {
            Methods.Add(m);
            foreach (var p in m.Parameters) Params.Add((m, p));
        }
        base.VisitConstructorBlock(node);
    }

    public override void VisitOperatorBlock(OperatorBlockSyntax node)
    {
        if (_model.GetDeclaredSymbol(node) is IMethodSymbol m) Methods.Add(m);
        base.VisitOperatorBlock(node);
    }

    // ── Property declarations ─────────────────────────────────────────────

    public override void VisitPropertyBlock(PropertyBlockSyntax node)
    {
        if (_model.GetDeclaredSymbol(node) is IPropertySymbol p)
        {
            Properties.Add(p);
            bool hasGet = node.Accessors.Any(
                a => a.IsKind(SyntaxKind.GetAccessorBlock));
            bool hasSet = node.Accessors.Any(
                a => a.IsKind(SyntaxKind.SetAccessorBlock));
            PropertyAccessors[p] = (hasGet, hasSet);
        }
        base.VisitPropertyBlock(node);
    }

    // Auto-properties (no accessor block)
    public override void VisitPropertyStatement(PropertyStatementSyntax node)
    {
        if (node.Parent is not PropertyBlockSyntax)
            if (_model.GetDeclaredSymbol(node) is IPropertySymbol p)
            {
                Properties.Add(p);
                PropertyAccessors[p] = (true, true);
            }
        base.VisitPropertyStatement(node);
    }

    // ── Fields / constants / enum members ────────────────────────────────

    public override void VisitFieldDeclaration(FieldDeclarationSyntax node)
    {
        foreach (var decl in node.Declarators)
        foreach (var name in decl.Names)
            if (_model.GetDeclaredSymbol(name) is IFieldSymbol f)
            {
                if (f.IsConst) Constants.Add(f);
                else           Fields.Add(f);
            }
        base.VisitFieldDeclaration(node);
    }

    public override void VisitEnumMemberDeclaration(EnumMemberDeclarationSyntax node)
    {
        if (_model.GetDeclaredSymbol(node) is IFieldSymbol f) EnumMembers.Add(f);
        base.VisitEnumMemberDeclaration(node);
    }

    // ── Events ────────────────────────────────────────────────────────────

    public override void VisitEventBlock(EventBlockSyntax node)
    {
        if (_model.GetDeclaredSymbol(node) is IEventSymbol e) Events.Add(e);
        base.VisitEventBlock(node);
    }

    public override void VisitEventStatement(EventStatementSyntax node)
    {
        if (node.Parent is not EventBlockSyntax)
            if (_model.GetDeclaredSymbol(node) is IEventSymbol e) Events.Add(e);
        base.VisitEventStatement(node);
    }

    // ── Local variables ───────────────────────────────────────────────────

    public override void VisitLocalDeclarationStatement(
        LocalDeclarationStatementSyntax node)
    {
        foreach (var decl in node.Declarators)
        foreach (var name in decl.Names)
            if (_model.GetDeclaredSymbol(name) is ILocalSymbol local)
            {
                var owner = FindOwningMethod(node);
                if (owner != null) Locals.Add((owner, local));
            }
        base.VisitLocalDeclarationStatement(node);
    }

    // ── Private helpers ───────────────────────────────────────────────────

    private IMethodSymbol? FindOwningMethod(SyntaxNode node)
    {
        var current = node.Parent;
        while (current != null)
        {
            var sym = current switch
            {
                MethodBlockSyntax      mb => _model.GetDeclaredSymbol(mb) as IMethodSymbol,
                ConstructorBlockSyntax cb => _model.GetDeclaredSymbol(cb) as IMethodSymbol,
                AccessorBlockSyntax    ab => _model.GetDeclaredSymbol(ab) as IMethodSymbol,
                _                        => null
            };
            if (sym != null) return sym;
            current = current.Parent;
        }
        return null;
    }
}
