// ============================================================
//  ReferenceCollector.cs
//  Single-pass VB syntax walker that records every symbol
//  reference and tracks field read/write separately.
//
//  BUILD FIXES vs previous version:
//   - AddressOfExpressionSyntax does NOT exist in VB.NET Roslyn.
//     AddressOf is represented as UnaryExpressionSyntax with kind
//     SyntaxKind.AddressOfExpression.
//   - StringLiteralSymbolPlaceholder completely removed — string
//     literals are now stored in a plain HashSet<string> field.
//     This eliminates all ISymbol / ImmutableArray<> build errors.
//   - Unused System.Collections.Immutable import removed.
// ============================================================
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.VisualBasic;
using Microsoft.CodeAnalysis.VisualBasic.Syntax;

namespace DeadCodeAnalyzer.Collectors;

public sealed class ReferenceCollector : VisualBasicSyntaxWalker
{
    private readonly SemanticModel _model;

    // Every symbol referenced anywhere in this tree
    public readonly HashSet<ISymbol> Used
        = new(SymbolEqualityComparer.Default);

    // Names extracted from known reflection API calls only
    // (GetMethod, GetProperty, GetField, GetMember, InvokeMember, CallByName).
    // Only these protect a method from being flagged dead — not every string
    // literal in the project (which caused false negatives with the old approach).
    public readonly HashSet<string> ReflectionNames
        = new(StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> ReflectionApis =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "GetMethod", "GetProperty", "GetField", "GetEvent",
            "GetMember", "GetMembers", "InvokeMember",
            "CallByName"
        };

    // Field read/write tracking: field → (wasWritten, wasRead)
    public readonly Dictionary<IFieldSymbol, (bool W, bool R)> FieldAccess
        = new(SymbolEqualityComparer.Default);

    public ReferenceCollector(SemanticModel model)
        : base(SyntaxWalkerDepth.Node)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
    }

    // ── Core mark helper ─────────────────────────────────────────────────

    private void Mark(ISymbol? sym)
    {
        if (sym == null) return;
        Used.Add(sym.OriginalDefinition);

        // Cascade: using a member implicitly uses its containing type
        if (sym.ContainingType != null)
            Used.Add(sym.ContainingType.OriginalDefinition);

        // Cascade: track containing namespace chain
        // (ImportAnalyzer uses this to determine which imports are live)
        var ns = sym.ContainingNamespace;
        while (ns != null && !ns.IsGlobalNamespace)
        {
            Used.Add(ns);
            ns = ns.ContainingNamespace;
        }
    }

    private void MarkFieldAccess(IFieldSymbol field, bool isWrite)
    {
        Mark(field);
        if (!FieldAccess.ContainsKey(field)) FieldAccess[field] = (false, false);
        var (w, r) = FieldAccess[field];
        FieldAccess[field] = isWrite ? (true, r) : (w, true);
    }

    // ── Invocations ──────────────────────────────────────────────────────

    public override void VisitInvocationExpression(InvocationExpressionSyntax node)
    {
        var info = _model.GetSymbolInfo(node);
        var sym  = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
        Mark(sym);
        TryExtractReflectionName(node, sym);
        base.VisitInvocationExpression(node);
    }

    public override void VisitObjectCreationExpression(
        ObjectCreationExpressionSyntax node)
    {
        var info = _model.GetSymbolInfo(node);
        if (info.Symbol is IMethodSymbol ctor)
        {
            Mark(ctor);
            Mark(ctor.ContainingType);
        }
        if (_model.GetTypeInfo(node).Type is INamedTypeSymbol t) Mark(t);
        base.VisitObjectCreationExpression(node);
    }

    // FIX: In VB.NET, AddressOf is a UnaryExpressionSyntax with kind
    // SyntaxKind.AddressOfExpression — NOT AddressOfExpressionSyntax.
    // This is the fix for the CS0246 error on AddressOfExpressionSyntax.
    public override void VisitUnaryExpression(UnaryExpressionSyntax node)
    {
        if (node.IsKind(SyntaxKind.AddressOfExpression))
        {
            var sym = _model.GetSymbolInfo(node.Operand).Symbol;
            Mark(sym);
        }
        base.VisitUnaryExpression(node);
    }

    // ── Member access ─────────────────────────────────────────────────────

    public override void VisitMemberAccessExpression(
        MemberAccessExpressionSyntax node)
    {
        Mark(_model.GetSymbolInfo(node).Symbol);
        base.VisitMemberAccessExpression(node);
    }

    // x?.Foo()
    public override void VisitConditionalAccessExpression(
        ConditionalAccessExpressionSyntax node)
    {
        Mark(_model.GetSymbolInfo(node).Symbol);
        base.VisitConditionalAccessExpression(node);
    }

    // ── Identifier resolution + field write/read tracking ────────────────

    public override void VisitIdentifierName(IdentifierNameSyntax node)
    {
        var sym = _model.GetSymbolInfo(node).Symbol;
        Mark(sym);

        if (sym is IFieldSymbol field)
            MarkFieldAccess(field, IsWriteContext(node));

        base.VisitIdentifierName(node);
    }

    // ── Assignment tracking (covers +=, -=, *=, /= etc.) ─────────────────

    public override void VisitAssignmentStatement(AssignmentStatementSyntax node)
    {
        // The left-hand side is a WRITE
        var sym = _model.GetSymbolInfo(node.Left).Symbol;
        if (sym is IFieldSymbol lhsField) MarkFieldAccess(lhsField, isWrite: true);
        else Mark(sym);
        base.VisitAssignmentStatement(node);
    }

    // For x = start To limit — control variable is a write
    public override void VisitForStatement(ForStatementSyntax node)
    {
        var sym = _model.GetSymbolInfo(node.ControlVariable).Symbol;
        if (sym is IFieldSymbol f) MarkFieldAccess(f, isWrite: true);
        else Mark(sym);
        base.VisitForStatement(node);
    }

    // For Each x In collection — control variable is a write
    public override void VisitForEachStatement(ForEachStatementSyntax node)
    {
        var sym = _model.GetSymbolInfo(node.ControlVariable).Symbol;
        if (sym is IFieldSymbol f) MarkFieldAccess(f, isWrite: true);
        else Mark(sym);
        base.VisitForEachStatement(node);
    }

    // ── ByRef argument → counts as write to the passed symbol ────────────

    public override void VisitSimpleArgument(SimpleArgumentSyntax node)
    {
        var paramSym = ResolveArgumentParameter(node);
        if (paramSym?.RefKind is RefKind.Ref or RefKind.Out)
        {
            var sym = _model.GetSymbolInfo(node.Expression).Symbol;
            if (sym is IFieldSymbol f) MarkFieldAccess(f, isWrite: true);
        }
        base.VisitSimpleArgument(node);
    }

    // ── Type-reference contexts ───────────────────────────────────────────

    public override void VisitSimpleAsClause(SimpleAsClauseSyntax node)
    {
        if (_model.GetTypeInfo(node.Type).Type is ISymbol t) Mark(t);
        base.VisitSimpleAsClause(node);
    }

    public override void VisitGenericName(GenericNameSyntax node)
    {
        Mark(_model.GetSymbolInfo(node).Symbol);
        foreach (var arg in node.TypeArgumentList.Arguments)
            if (_model.GetTypeInfo(arg).Type is ISymbol t) Mark(t);
        base.VisitGenericName(node);
    }

    public override void VisitGetTypeExpression(GetTypeExpressionSyntax node)
    {
        if (_model.GetTypeInfo(node.Type).Type is ISymbol t) Mark(t);
        base.VisitGetTypeExpression(node);
    }

    // TypeOf x Is T — marks T used
    public override void VisitTypeOfExpression(TypeOfExpressionSyntax node)
    {
        if (_model.GetTypeInfo(node.Type).Type is ISymbol t) Mark(t);
        base.VisitTypeOfExpression(node);
    }

    public override void VisitNameOfExpression(NameOfExpressionSyntax node)
    {
        Mark(_model.GetSymbolInfo(node.Argument).Symbol);
        base.VisitNameOfExpression(node);
    }

    // ── Cast expressions ──────────────────────────────────────────────────

    public override void VisitCTypeExpression(CTypeExpressionSyntax node)
    {
        if (_model.GetTypeInfo(node.Type).Type is ISymbol t) Mark(t);
        base.VisitCTypeExpression(node);
    }

    public override void VisitDirectCastExpression(DirectCastExpressionSyntax node)
    {
        if (_model.GetTypeInfo(node.Type).Type is ISymbol t) Mark(t);
        base.VisitDirectCastExpression(node);
    }

    public override void VisitTryCastExpression(TryCastExpressionSyntax node)
    {
        if (_model.GetTypeInfo(node.Type).Type is ISymbol t) Mark(t);
        base.VisitTryCastExpression(node);
    }

    // ── Inheritance / implementation ─────────────────────────────────────

    public override void VisitInheritsStatement(InheritsStatementSyntax node)
    {
        foreach (var t in node.Types) Mark(_model.GetSymbolInfo(t).Symbol);
        base.VisitInheritsStatement(node);
    }

    public override void VisitImplementsStatement(ImplementsStatementSyntax node)
    {
        foreach (var t in node.Types) Mark(_model.GetSymbolInfo(t).Symbol);
        base.VisitImplementsStatement(node);
    }

    // ── Event handling ────────────────────────────────────────────────────

    public override void VisitAddRemoveHandlerStatement(
        AddRemoveHandlerStatementSyntax node)
    {
        Mark(_model.GetSymbolInfo(node.EventExpression).Symbol);
        // DelegateExpression is often AddressOf X — handled by
        // VisitUnaryExpression above, but mark directly too for safety
        Mark(_model.GetSymbolInfo(node.DelegateExpression).Symbol);
        base.VisitAddRemoveHandlerStatement(node);
    }

    public override void VisitRaiseEventStatement(RaiseEventStatementSyntax node)
    {
        Mark(_model.GetSymbolInfo(node.Name).Symbol);
        base.VisitRaiseEventStatement(node);
    }

    public override void VisitHandlesClauseItem(HandlesClauseItemSyntax node)
    {
        Mark(_model.GetSymbolInfo(node.EventMember).Symbol);
        base.VisitHandlesClauseItem(node);
    }

    // ── Attribute usage ───────────────────────────────────────────────────

    public override void VisitAttribute(AttributeSyntax node)
    {
        Mark(_model.GetSymbolInfo(node).Symbol);
        base.VisitAttribute(node);
    }

    // ── Object initializers: New Foo With { .X = 1 } ─────────────────────

    public override void VisitNamedFieldInitializer(NamedFieldInitializerSyntax node)
    {
        var sym = _model.GetSymbolInfo(node.Name).Symbol;
        Mark(sym);
        if (sym is IFieldSymbol f)    MarkFieldAccess(f, isWrite: true);
        if (sym is IPropertySymbol p) Used.Add(p.OriginalDefinition);
        base.VisitNamedFieldInitializer(node);
    }

    // ── MyBase / MyClass ──────────────────────────────────────────────────

    public override void VisitMyBaseExpression(MyBaseExpressionSyntax node)
    {
        if (_model.GetTypeInfo(node).Type is ISymbol t) Mark(t);
        base.VisitMyBaseExpression(node);
    }

    public override void VisitMyClassExpression(MyClassExpressionSyntax node)
    {
        if (_model.GetTypeInfo(node).Type is ISymbol t) Mark(t);
        base.VisitMyClassExpression(node);
    }

    // String literals are NOT collected broadly anymore.
    // Only targeted reflection-API arguments are captured via
    // TryExtractReflectionName() in VisitInvocationExpression.

    // ── Reflection name extraction ────────────────────────────────────────
    // Detects calls to known reflection APIs and captures the member-name
    // string argument, so SafeListBuilder can protect ONLY those methods
    // that are genuinely invoked via reflection — not every method whose
    // name coincidentally appears anywhere in a string literal.
    //
    // Supported patterns:
    //   GetType(T).GetMethod("Name")  → protects method "Name"
    //   GetType(T).GetProperty("Name") → protects property "Name"
    //   CallByName(obj, "Name", ...)   → protects method "Name"
    private void TryExtractReflectionName(InvocationExpressionSyntax node, ISymbol? sym)
    {
        if (sym == null || !ReflectionApis.Contains(sym.Name)) return;

        var args = node.ArgumentList.Arguments
                       .OfType<SimpleArgumentSyntax>()
                       .ToList();

        // CallByName(obj, "memberName", CallType.Method) — name is 2nd arg (index 1)
        // All others: GetMethod("name"), GetProperty("name") — name is 1st arg (index 0)
        int idx = sym.Name.Equals("CallByName", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

        if (idx < args.Count &&
            args[idx].Expression is LiteralExpressionSyntax lit &&
            lit.IsKind(SyntaxKind.StringLiteralExpression))
        {
            var name = lit.Token.ValueText;
            if (!string.IsNullOrWhiteSpace(name))
                ReflectionNames.Add(name);
        }
    }

    // ── Private helpers ───────────────────────────────────────────────────

    // Returns true when the identifier is in an lvalue (write) context
    private static bool IsWriteContext(IdentifierNameSyntax node)
    {
        var parent = node.Parent;

        // Simple or compound assignment: left side
        if (parent is AssignmentStatementSyntax assign && assign.Left == node)
            return true;

        // For loop control variable
        if (parent is ForStatementSyntax forStmt &&
            forStmt.ControlVariable == node)
            return true;

        if (parent is ForEachStatementSyntax forEach &&
            forEach.ControlVariable == node)
            return true;

        // Member access on left of assignment: obj.Field = val
        if (parent is MemberAccessExpressionSyntax ma && ma.Name == node)
            if (ma.Parent is AssignmentStatementSyntax a2 && a2.Left == ma)
                return true;

        return false;
    }

    private IParameterSymbol? ResolveArgumentParameter(SimpleArgumentSyntax argNode)
    {
        if (argNode.Parent is not ArgumentListSyntax argList) return null;
        var invoked = argList.Parent;
        ISymbol? invSym = invoked switch
        {
            InvocationExpressionSyntax    inv => _model.GetSymbolInfo(inv).Symbol,
            ObjectCreationExpressionSyntax oc => _model.GetSymbolInfo(oc).Symbol,
            _                                 => null
        };
        if (invSym is not IMethodSymbol method) return null;
        int idx = argList.Arguments.IndexOf(argNode);
        return idx >= 0 && idx < method.Parameters.Length
            ? method.Parameters[idx] : null;
    }
}
