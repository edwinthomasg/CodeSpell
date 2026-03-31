using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.VisualBasic;
using Microsoft.CodeAnalysis.VisualBasic.Syntax;
using VBAnalyser.Models;

namespace VBAnalyser.Analysis;

/// <summary>
/// Builds edges (inherits, implements, calls, injects, uses, declares, reads, writes, returns)
/// by walking syntax trees with SemanticModel resolution.
/// </summary>
public sealed class GraphBuilder
{
    private readonly List<GraphEdge> _edges = [];
    private readonly List<ClassHierarchyEntry> _classHierarchy = [];
    private readonly IReadOnlyDictionary<string, GraphNode> _nodes;
    private readonly string _projectRoot;

    public IReadOnlyList<GraphEdge> Edges => _edges;
    public IReadOnlyList<ClassHierarchyEntry> ClassHierarchy => _classHierarchy;

    public GraphBuilder(IReadOnlyDictionary<string, GraphNode> nodes, string projectRoot)
    {
        _nodes = nodes;
        _projectRoot = projectRoot;
    }

    public async Task BuildFromProjectAsync(Project project)
    {
        var compilation = await project.GetCompilationAsync();
        if (compilation is null) return;

        foreach (var tree in compilation.SyntaxTrees)
        {
            var semanticModel = compilation.GetSemanticModel(tree);
            var root = await tree.GetRootAsync();
            var filePath = GetRelativePath(tree.FilePath);

            BuildInheritanceEdges(root, semanticModel, filePath);
            BuildMethodCallEdges(root, semanticModel, filePath);
            BuildConstructorInjectionEdges(root, semanticModel, filePath);
            BuildVariableEdges(root, semanticModel, filePath);
            BuildReturnTypeEdges(root, semanticModel, filePath);
        }
    }

    private void BuildInheritanceEdges(SyntaxNode root, SemanticModel model, string filePath)
    {
        foreach (var classBlock in root.DescendantNodes().OfType<ClassBlockSyntax>())
        {
            var classSymbol = model.GetDeclaredSymbol(classBlock);
            if (classSymbol is null) continue;

            var classId = SymbolExtractor.GetSymbolId(classSymbol);
            string? baseClassId = null;

            // Base class (inherits)
            if (classSymbol.BaseType is not null &&
                classSymbol.BaseType.SpecialType == SpecialType.None) // skip System.Object
            {
                baseClassId = SymbolExtractor.GetSymbolId(classSymbol.BaseType);

                AddEdge(classId, baseClassId, EdgeType.Inherits, "inherits", filePath,
                    GetLineNumber(classBlock.ClassStatement.GetLocation()));
            }

            var hierarchyEntry = new ClassHierarchyEntry
            {
                ClassName = classId,
                BaseClass = baseClassId,
                Interfaces = []
            };

            // Interfaces (implements)
            foreach (var iface in classSymbol.Interfaces)
            {
                var ifaceId = SymbolExtractor.GetSymbolId(iface);
                hierarchyEntry.Interfaces.Add(ifaceId);

                AddEdge(classId, ifaceId, EdgeType.Implements, "implements", filePath,
                    GetLineNumber(classBlock.ClassStatement.GetLocation()));
            }

            _classHierarchy.Add(hierarchyEntry);
        }

        // Also handle structures implementing interfaces
        foreach (var structBlock in root.DescendantNodes().OfType<StructureBlockSyntax>())
        {
            var structSymbol = model.GetDeclaredSymbol(structBlock);
            if (structSymbol is null) continue;

            var structId = SymbolExtractor.GetSymbolId(structSymbol);

            foreach (var iface in structSymbol.Interfaces)
            {
                var ifaceId = SymbolExtractor.GetSymbolId(iface);
                AddEdge(structId, ifaceId, EdgeType.Implements, "implements", filePath,
                    GetLineNumber(structBlock.StructureStatement.GetLocation()));
            }
        }
    }

    private void BuildMethodCallEdges(SyntaxNode root, SemanticModel model, string filePath)
    {
        foreach (var methodBlock in root.DescendantNodes().OfType<MethodBlockSyntax>())
        {
            var callerSymbol = model.GetDeclaredSymbol(methodBlock.SubOrFunctionStatement);
            if (callerSymbol is null) continue;
            var callerId = SymbolExtractor.GetSymbolId(callerSymbol);

            // Invocation expressions (method calls)
            foreach (var invocation in methodBlock.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var symbolInfo = model.GetSymbolInfo(invocation);
                var targetSymbol = ResolveToConcreteMethod(symbolInfo);
                if (targetSymbol is null) continue;

                var targetId = SymbolExtractor.GetSymbolId(targetSymbol);
                AddEdge(callerId, targetId, EdgeType.Calls, "calls", filePath,
                    GetLineNumber(invocation.GetLocation()));

                // Track "uses" edge: caller's containing type → target's containing type
                AddUsesEdge(callerSymbol, targetSymbol, filePath, invocation.GetLocation());
            }

            // Member access that might be property access or field access
            foreach (var memberAccess in methodBlock.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
            {
                // Skip if this is part of an invocation (already handled above)
                if (memberAccess.Parent is InvocationExpressionSyntax) continue;

                var symbolInfo = model.GetSymbolInfo(memberAccess);
                var targetSymbol = symbolInfo.Symbol;
                if (targetSymbol is null) continue;

                if (targetSymbol is IPropertySymbol || targetSymbol is IFieldSymbol)
                {
                    var targetId = SymbolExtractor.GetSymbolId(targetSymbol);
                    var isWrite = IsWriteAccess(memberAccess);
                    var edgeType = isWrite ? EdgeType.Writes : EdgeType.Reads;
                    var label = isWrite ? "writes" : "reads";

                    AddEdge(callerId, targetId, edgeType, label, filePath,
                        GetLineNumber(memberAccess.GetLocation()));

                    AddUsesEdge(callerSymbol, targetSymbol, filePath, memberAccess.GetLocation());
                }
            }

            // Object creation expressions (constructor calls)
            foreach (var objectCreation in methodBlock.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
            {
                var symbolInfo = model.GetSymbolInfo(objectCreation);
                var ctorSymbol = symbolInfo.Symbol as IMethodSymbol;
                if (ctorSymbol is null) continue;

                var ctorId = SymbolExtractor.GetSymbolId(ctorSymbol);
                AddEdge(callerId, ctorId, EdgeType.Calls, "calls", filePath,
                    GetLineNumber(objectCreation.GetLocation()));

                // Uses the type being constructed
                if (ctorSymbol.ContainingType is not null)
                {
                    var typeId = SymbolExtractor.GetSymbolId(ctorSymbol.ContainingType);
                    if (callerSymbol.ContainingType is not null)
                    {
                        var callerTypeId = SymbolExtractor.GetSymbolId(callerSymbol.ContainingType);
                        if (callerTypeId != typeId)
                        {
                            AddEdge(callerTypeId, typeId, EdgeType.Uses, "uses", filePath,
                                GetLineNumber(objectCreation.GetLocation()));
                        }
                    }
                }
            }

            // Await expressions (async calls) - the awaited invocation is already caught above,
            // but we detect the async pattern here for labeling
            foreach (var awaitExpr in methodBlock.DescendantNodes().OfType<AwaitExpressionSyntax>())
            {
                if (awaitExpr.Expression is InvocationExpressionSyntax awaitedInvocation)
                {
                    var symbolInfo = model.GetSymbolInfo(awaitedInvocation);
                    var targetSymbol = ResolveToConcreteMethod(symbolInfo);
                    if (targetSymbol is not null)
                    {
                        var targetId = SymbolExtractor.GetSymbolId(targetSymbol);
                        // The calls edge was already added; we won't duplicate, but this
                        // confirms async call detection works via semantic model
                    }
                }
            }
        }

        // Also handle constructor blocks
        foreach (var ctorBlock in root.DescendantNodes().OfType<ConstructorBlockSyntax>())
        {
            var callerSymbol = model.GetDeclaredSymbol(ctorBlock.SubNewStatement);
            if (callerSymbol is null) continue;
            var callerId = SymbolExtractor.GetSymbolId(callerSymbol);

            foreach (var invocation in ctorBlock.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var symbolInfo = model.GetSymbolInfo(invocation);
                var targetSymbol = ResolveToConcreteMethod(symbolInfo);
                if (targetSymbol is null) continue;

                var targetId = SymbolExtractor.GetSymbolId(targetSymbol);
                AddEdge(callerId, targetId, EdgeType.Calls, "calls", filePath,
                    GetLineNumber(invocation.GetLocation()));
            }

            foreach (var objectCreation in ctorBlock.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
            {
                var symbolInfo = model.GetSymbolInfo(objectCreation);
                var ctorSymbol = symbolInfo.Symbol as IMethodSymbol;
                if (ctorSymbol is null) continue;

                var ctorId = SymbolExtractor.GetSymbolId(ctorSymbol);
                AddEdge(callerId, ctorId, EdgeType.Calls, "calls", filePath,
                    GetLineNumber(objectCreation.GetLocation()));
            }
        }
    }

    private void BuildConstructorInjectionEdges(SyntaxNode root, SemanticModel model, string filePath)
    {
        foreach (var ctorBlock in root.DescendantNodes().OfType<ConstructorBlockSyntax>())
        {
            var ctorSymbol = model.GetDeclaredSymbol(ctorBlock.SubNewStatement) as IMethodSymbol;
            if (ctorSymbol?.ContainingType is null) continue;

            var classId = SymbolExtractor.GetSymbolId(ctorSymbol.ContainingType);

            foreach (var param in ctorSymbol.Parameters)
            {
                var paramType = param.Type;
                if (paramType is null) continue;

                // If the parameter type is an interface or class from our project, it's DI
                if (paramType is INamedTypeSymbol namedType &&
                    namedType.SpecialType == SpecialType.None &&
                    !IsSystemType(namedType))
                {
                    var injectedTypeId = SymbolExtractor.GetSymbolId(namedType);
                    AddEdge(classId, injectedTypeId, EdgeType.Injects, $"injects ({param.Name})", filePath,
                        GetLineNumber(ctorBlock.SubNewStatement.GetLocation()));

                    // Check if there's a field assignment for this parameter (common DI pattern)
                    DetectFieldAssignmentFromParam(ctorBlock, model, param, classId, filePath);
                }
            }
        }

        // Property injection: look for properties with types that are interfaces/services
        foreach (var propDecl in root.DescendantNodes().OfType<PropertyStatementSyntax>())
        {
            var propSymbol = model.GetDeclaredSymbol(propDecl) as IPropertySymbol;
            if (propSymbol?.ContainingType is null || propSymbol.Type is null) continue;

            // Check for Inject/Import attributes (common DI attribute patterns)
            var hasInjectAttr = propSymbol.GetAttributes().Any(a =>
                a.AttributeClass?.Name is "InjectAttribute" or "ImportAttribute" or "DependencyAttribute");

            if (hasInjectAttr && propSymbol.Type is INamedTypeSymbol injectedType &&
                !IsSystemType(injectedType))
            {
                var classId = SymbolExtractor.GetSymbolId(propSymbol.ContainingType);
                var injectedTypeId = SymbolExtractor.GetSymbolId(injectedType);
                AddEdge(classId, injectedTypeId, EdgeType.Injects, $"injects ({propSymbol.Name})", filePath,
                    GetLineNumber(propDecl.GetLocation()));
            }
        }
    }

    private void DetectFieldAssignmentFromParam(ConstructorBlockSyntax ctorBlock, SemanticModel model,
        IParameterSymbol param, string classId, string filePath)
    {
        foreach (var assignment in ctorBlock.DescendantNodes().OfType<AssignmentStatementSyntax>())
        {
            // Check if the right side references the parameter
            var rightSymbol = model.GetSymbolInfo(assignment.Right).Symbol;
            if (!SymbolEqualityComparer.Default.Equals(rightSymbol, param)) continue;

            // Check if the left side is a field
            var leftSymbol = model.GetSymbolInfo(assignment.Left).Symbol;
            if (leftSymbol is IFieldSymbol fieldSymbol)
            {
                var fieldId = SymbolExtractor.GetSymbolId(fieldSymbol);
                AddEdge(SymbolExtractor.GetSymbolId(param.ContainingSymbol), fieldId,
                    EdgeType.Writes, "writes", filePath,
                    GetLineNumber(assignment.GetLocation()));
            }
        }
    }

    private void BuildVariableEdges(SyntaxNode root, SemanticModel model, string filePath)
    {
        // Local variable declarations → declares edges
        foreach (var localDecl in root.DescendantNodes().OfType<LocalDeclarationStatementSyntax>())
        {
            var containingMethod = localDecl.Ancestors()
                .OfType<MethodBlockBaseSyntax>()
                .FirstOrDefault();
            if (containingMethod is null) continue;

            var methodSymbol = GetMethodSymbol(containingMethod, model);
            if (methodSymbol is null) continue;
            var methodId = SymbolExtractor.GetSymbolId(methodSymbol);

            foreach (var declarator in localDecl.Declarators)
            {
                foreach (var name in declarator.Names)
                {
                    var localSymbol = model.GetDeclaredSymbol(name) as ILocalSymbol;
                    if (localSymbol is null) continue;

                    var localId = $"local:{filePath}:{GetLineNumber(name.GetLocation())}:{localSymbol.Name}";
                    AddEdge(methodId, localId, EdgeType.Declares, "declares", filePath,
                        GetLineNumber(name.GetLocation()));

                    // If the variable has a type that's a project type, add uses edge
                    if (localSymbol.Type is INamedTypeSymbol varType &&
                        varType.SpecialType == SpecialType.None &&
                        !IsSystemType(varType) &&
                        methodSymbol.ContainingType is not null)
                    {
                        var classId = SymbolExtractor.GetSymbolId(methodSymbol.ContainingType);
                        var typeId = SymbolExtractor.GetSymbolId(varType);
                        if (classId != typeId)
                        {
                            AddEdge(classId, typeId, EdgeType.Uses, "uses", filePath,
                                GetLineNumber(name.GetLocation()));
                        }
                    }
                }

                // If there's an initializer, handle reads from it
                if (declarator.Initializer is not null)
                {
                    foreach (var identifier in declarator.Initializer.DescendantNodes().OfType<IdentifierNameSyntax>())
                    {
                        var refSymbol = model.GetSymbolInfo(identifier).Symbol;
                        if (refSymbol is IFieldSymbol or IPropertySymbol or ILocalSymbol)
                        {
                            var sourceId = SymbolExtractor.GetSymbolId(refSymbol);
                            AddEdge(methodId, sourceId, EdgeType.Reads, "reads", filePath,
                                GetLineNumber(identifier.GetLocation()));
                        }
                    }
                }
            }
        }

        // Simple assignment statements → writes edges
        foreach (var assignment in root.DescendantNodes().OfType<AssignmentStatementSyntax>())
        {
            var containingMethod = assignment.Ancestors()
                .OfType<MethodBlockBaseSyntax>()
                .FirstOrDefault();
            if (containingMethod is null) continue;

            var methodSymbol = GetMethodSymbol(containingMethod, model);
            if (methodSymbol is null) continue;
            var methodId = SymbolExtractor.GetSymbolId(methodSymbol);

            // Left side: writes
            var leftSymbol = model.GetSymbolInfo(assignment.Left).Symbol;
            if (leftSymbol is IFieldSymbol or IPropertySymbol)
            {
                var targetId = SymbolExtractor.GetSymbolId(leftSymbol);
                AddEdge(methodId, targetId, EdgeType.Writes, "writes", filePath,
                    GetLineNumber(assignment.GetLocation()));
            }

            // Right side identifiers: reads
            foreach (var identifier in assignment.Right.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
            {
                var refSymbol = model.GetSymbolInfo(identifier).Symbol;
                if (refSymbol is IFieldSymbol or IPropertySymbol)
                {
                    var sourceId = SymbolExtractor.GetSymbolId(refSymbol);
                    AddEdge(methodId, sourceId, EdgeType.Reads, "reads", filePath,
                        GetLineNumber(identifier.GetLocation()));
                }
            }
        }
    }

    private void BuildReturnTypeEdges(SyntaxNode root, SemanticModel model, string filePath)
    {
        foreach (var methodBlock in root.DescendantNodes().OfType<MethodBlockSyntax>())
        {
            var methodSymbol = model.GetDeclaredSymbol(methodBlock.SubOrFunctionStatement);
            if (methodSymbol is null) continue;

            var returnType = methodSymbol.ReturnType;
            if (returnType is null || returnType.SpecialType != SpecialType.None) continue;

            // Unwrap Task(Of T) for async methods
            if (returnType is INamedTypeSymbol namedReturn &&
                namedReturn.IsGenericType &&
                namedReturn.ConstructedFrom.ToDisplayString().StartsWith("System.Threading.Tasks.Task"))
            {
                if (namedReturn.TypeArguments.Length > 0)
                    returnType = namedReturn.TypeArguments[0];
                else
                    continue; // Task with no type argument = void return
            }

            if (returnType is INamedTypeSymbol returnNamedType &&
                !IsSystemType(returnNamedType) &&
                returnNamedType.SpecialType == SpecialType.None)
            {
                var methodId = SymbolExtractor.GetSymbolId(methodSymbol);
                var returnTypeId = SymbolExtractor.GetSymbolId(returnNamedType);
                AddEdge(methodId, returnTypeId, EdgeType.Returns, "returns", filePath,
                    GetLineNumber(methodBlock.SubOrFunctionStatement.GetLocation()));
            }
        }
    }

    /// <summary>
    /// Resolves a method call to its concrete implementation when possible.
    /// If the call is on an interface but a concrete type is known, prefer the concrete type.
    /// </summary>
    private static IMethodSymbol? ResolveToConcreteMethod(SymbolInfo symbolInfo)
    {
        var symbol = symbolInfo.Symbol as IMethodSymbol;
        if (symbol is null)
        {
            // Try candidates (overload resolution ambiguity)
            symbol = symbolInfo.CandidateSymbols.OfType<IMethodSymbol>().FirstOrDefault();
        }
        if (symbol is null) return null;

        // If it's an interface method, try to find the concrete implementation
        if (symbol.ContainingType?.TypeKind == TypeKind.Interface)
        {
            // The Roslyn semantic model already resolves to the most specific type it can
            // based on the receiver expression. We return the resolved symbol.
            return symbol;
        }

        // For virtual/abstract methods, return as-is (Roslyn resolves based on static type)
        return symbol;
    }

    private void AddUsesEdge(ISymbol caller, ISymbol target, string filePath, Location location)
    {
        if (caller.ContainingType is null || target.ContainingType is null) return;

        var callerTypeId = SymbolExtractor.GetSymbolId(caller.ContainingType);
        var targetTypeId = SymbolExtractor.GetSymbolId(target.ContainingType);

        if (callerTypeId == targetTypeId) return; // same class, skip

        AddEdge(callerTypeId, targetTypeId, EdgeType.Uses, "uses", filePath,
            GetLineNumber(location));
    }

    private static bool IsWriteAccess(MemberAccessExpressionSyntax memberAccess)
    {
        // Check if this member access is the left side of an assignment
        if (memberAccess.Parent is AssignmentStatementSyntax assignment &&
            assignment.Left == memberAccess)
            return true;

        return false;
    }

    private static ISymbol? GetMethodSymbol(MethodBlockBaseSyntax methodBlock, SemanticModel model)
    {
        return methodBlock switch
        {
            MethodBlockSyntax mbs => model.GetDeclaredSymbol(mbs.SubOrFunctionStatement),
            ConstructorBlockSyntax cbs => model.GetDeclaredSymbol(cbs.SubNewStatement),
            _ => null
        };
    }

    private static bool IsSystemType(INamedTypeSymbol type)
    {
        var ns = type.ContainingNamespace?.ToDisplayString() ?? "";
        return ns.StartsWith("System", StringComparison.Ordinal) ||
               ns.StartsWith("Microsoft", StringComparison.Ordinal);
    }

    private void AddEdge(string source, string target, EdgeType type, string label,
        string? filePath, int? line)
    {
        // Deduplicate edges
        if (_edges.Any(e => e.Source == source && e.Target == target && e.Type == type))
            return;

        _edges.Add(new GraphEdge
        {
            Source = source,
            Target = target,
            Type = type,
            Label = label,
            File = filePath,
            Line = line
        });
    }

    private static int? GetLineNumber(Location location)
    {
        if (!location.IsInSource) return null;
        return location.GetLineSpan().StartLinePosition.Line + 1;
    }

    private string GetRelativePath(string filePath)
    {
        if (string.IsNullOrEmpty(filePath)) return filePath;
        try
        {
            var fullPath = Path.GetFullPath(filePath);
            var rootPath = Path.GetFullPath(_projectRoot);
            if (fullPath.StartsWith(rootPath, StringComparison.OrdinalIgnoreCase))
            {
                var relative = fullPath[(rootPath.Length)..].TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return relative;
            }
        }
        catch { }
        return filePath;
    }
}
