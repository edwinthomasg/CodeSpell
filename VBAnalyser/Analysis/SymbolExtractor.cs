using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.VisualBasic;
using Microsoft.CodeAnalysis.VisualBasic.Syntax;
using VBAnalyser.Models;

namespace VBAnalyser.Analysis;

/// <summary>
/// Extracts symbol information from VB.NET syntax trees using SemanticModel.
/// Produces GraphNode instances for classes, interfaces, methods, fields, properties, and variables.
/// </summary>
public sealed class SymbolExtractor
{
    private readonly Dictionary<string, GraphNode> _nodes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _entryPoints = new(StringComparer.Ordinal);
    private readonly string _projectRoot;

    public IReadOnlyDictionary<string, GraphNode> Nodes => _nodes;
    public IReadOnlySet<string> EntryPoints => _entryPoints;

    public SymbolExtractor(string projectRoot)
    {
        _projectRoot = projectRoot;
    }

    public async Task ExtractFromProjectAsync(Project project)
    {
        var compilation = await project.GetCompilationAsync();
        if (compilation is null) return;

        foreach (var tree in compilation.SyntaxTrees)
        {
            var semanticModel = compilation.GetSemanticModel(tree);
            var root = await tree.GetRootAsync();
            var filePath = GetRelativePath(tree.FilePath);

            ExtractTypes(root, semanticModel, filePath);
            ExtractMethods(root, semanticModel, filePath);
            ExtractFields(root, semanticModel, filePath);
            ExtractProperties(root, semanticModel, filePath);
            ExtractLocalVariables(root, semanticModel, filePath);
        }
    }

    private void ExtractTypes(SyntaxNode root, SemanticModel model, string filePath)
    {
        // Classes
        foreach (var classDecl in root.DescendantNodes().OfType<ClassBlockSyntax>())
        {
            var symbol = model.GetDeclaredSymbol(classDecl);
            if (symbol is null) continue;
            AddTypeNode(symbol, NodeType.Class, filePath, classDecl.ClassStatement.GetLocation());
            DetectEntryPoints(symbol);
        }

        // Interfaces
        foreach (var ifaceDecl in root.DescendantNodes().OfType<InterfaceBlockSyntax>())
        {
            var symbol = model.GetDeclaredSymbol(ifaceDecl);
            if (symbol is null) continue;
            AddTypeNode(symbol, NodeType.Interface, filePath, ifaceDecl.InterfaceStatement.GetLocation());
        }

        // Modules
        foreach (var moduleDecl in root.DescendantNodes().OfType<ModuleBlockSyntax>())
        {
            var symbol = model.GetDeclaredSymbol(moduleDecl);
            if (symbol is null) continue;
            AddTypeNode(symbol, NodeType.Module, filePath, moduleDecl.ModuleStatement.GetLocation());
            DetectEntryPoints(symbol);
        }

        // Structures
        foreach (var structDecl in root.DescendantNodes().OfType<StructureBlockSyntax>())
        {
            var symbol = model.GetDeclaredSymbol(structDecl);
            if (symbol is null) continue;
            AddTypeNode(symbol, NodeType.Structure, filePath, structDecl.StructureStatement.GetLocation());
        }

        // Enums
        foreach (var enumDecl in root.DescendantNodes().OfType<EnumBlockSyntax>())
        {
            var symbol = model.GetDeclaredSymbol(enumDecl);
            if (symbol is null) continue;
            AddTypeNode(symbol, NodeType.Enum, filePath, enumDecl.EnumStatement.GetLocation());
        }
    }

    private void ExtractMethods(SyntaxNode root, SemanticModel model, string filePath)
    {
        foreach (var methodDecl in root.DescendantNodes().OfType<MethodBlockSyntax>())
        {
            var symbol = model.GetDeclaredSymbol(methodDecl.SubOrFunctionStatement);
            if (symbol is null) continue;

            var nodeType = symbol.MethodKind == MethodKind.Constructor
                ? NodeType.Constructor
                : NodeType.Method;

            var id = GetSymbolId(symbol);
            if (_nodes.ContainsKey(id)) continue;

            var node = new GraphNode
            {
                Id = id,
                Name = symbol.Name,
                QualifiedName = GetQualifiedName(symbol),
                Type = nodeType,
                File = filePath,
                Line = GetLineNumber(methodDecl.SubOrFunctionStatement.GetLocation()),
                Modifiers = GetModifiers(symbol),
                ContainingType = symbol.ContainingType is not null
                    ? GetSymbolId(symbol.ContainingType)
                    : null
            };

            _nodes[id] = node;

            // Detect Sub Main entry points
            if (symbol.Name.Equals("Main", StringComparison.OrdinalIgnoreCase) &&
                symbol.IsStatic() &&
                symbol.ReturnsVoid &&
                symbol.DeclaredAccessibility == Accessibility.Public)
            {
                node.IsEntryPoint = true;
                _entryPoints.Add(id);
            }
        }

        // Constructors declared via Sub New
        foreach (var ctorDecl in root.DescendantNodes().OfType<ConstructorBlockSyntax>())
        {
            var symbol = model.GetDeclaredSymbol(ctorDecl.SubNewStatement);
            if (symbol is null) continue;

            var id = GetSymbolId(symbol);
            if (_nodes.ContainsKey(id)) continue;

            _nodes[id] = new GraphNode
            {
                Id = id,
                Name = ".ctor",
                QualifiedName = GetQualifiedName(symbol),
                Type = NodeType.Constructor,
                File = filePath,
                Line = GetLineNumber(ctorDecl.SubNewStatement.GetLocation()),
                Modifiers = GetModifiers(symbol),
                ContainingType = symbol.ContainingType is not null
                    ? GetSymbolId(symbol.ContainingType)
                    : null
            };
        }
    }

    private void ExtractFields(SyntaxNode root, SemanticModel model, string filePath)
    {
        foreach (var fieldDecl in root.DescendantNodes().OfType<FieldDeclarationSyntax>())
        {
            foreach (var declarator in fieldDecl.Declarators)
            {
                foreach (var name in declarator.Names)
                {
                    var symbol = model.GetDeclaredSymbol(name);
                    if (symbol is not IFieldSymbol fieldSymbol) continue;

                    var id = GetSymbolId(fieldSymbol);
                    if (_nodes.ContainsKey(id)) continue;

                    _nodes[id] = new GraphNode
                    {
                        Id = id,
                        Name = fieldSymbol.Name,
                        QualifiedName = GetQualifiedName(fieldSymbol),
                        Type = NodeType.Field,
                        File = filePath,
                        Line = GetLineNumber(name.GetLocation()),
                        Modifiers = GetFieldModifiers(fieldSymbol),
                        ContainingType = fieldSymbol.ContainingType is not null
                            ? GetSymbolId(fieldSymbol.ContainingType)
                            : null
                    };
                }
            }
        }
    }

    private void ExtractProperties(SyntaxNode root, SemanticModel model, string filePath)
    {
        foreach (var propDecl in root.DescendantNodes().OfType<PropertyStatementSyntax>())
        {
            var symbol = model.GetDeclaredSymbol(propDecl);
            if (symbol is not IPropertySymbol propSymbol) continue;

            var id = GetSymbolId(propSymbol);
            if (_nodes.ContainsKey(id)) continue;

            _nodes[id] = new GraphNode
            {
                Id = id,
                Name = propSymbol.Name,
                QualifiedName = GetQualifiedName(propSymbol),
                Type = NodeType.Property,
                File = filePath,
                Line = GetLineNumber(propDecl.GetLocation()),
                Modifiers = GetModifiers(propSymbol),
                ContainingType = propSymbol.ContainingType is not null
                    ? GetSymbolId(propSymbol.ContainingType)
                    : null
            };
        }
    }

    private void ExtractLocalVariables(SyntaxNode root, SemanticModel model, string filePath)
    {
        foreach (var localDecl in root.DescendantNodes().OfType<LocalDeclarationStatementSyntax>())
        {
            foreach (var declarator in localDecl.Declarators)
            {
                foreach (var name in declarator.Names)
                {
                    var symbol = model.GetDeclaredSymbol(name);
                    if (symbol is not ILocalSymbol localSymbol) continue;

                    var id = $"local:{filePath}:{GetLineNumber(name.GetLocation())}:{localSymbol.Name}";
                    if (_nodes.ContainsKey(id)) continue;

                    var containingMethod = name.Ancestors()
                        .OfType<MethodBlockBaseSyntax>()
                        .FirstOrDefault();

                    string? containingMethodId = null;
                    if (containingMethod is not null)
                    {
                        var methodSymbol = model.GetDeclaredSymbol(containingMethod) ??
                                           (containingMethod is MethodBlockSyntax mbs
                                               ? model.GetDeclaredSymbol(mbs.SubOrFunctionStatement)
                                               : null);
                        if (methodSymbol is not null)
                            containingMethodId = GetSymbolId(methodSymbol);
                    }

                    _nodes[id] = new GraphNode
                    {
                        Id = id,
                        Name = localSymbol.Name,
                        QualifiedName = $"{containingMethodId ?? "unknown"}.{localSymbol.Name}",
                        Type = NodeType.Variable,
                        File = filePath,
                        Line = GetLineNumber(name.GetLocation()),
                        ContainingType = containingMethodId
                    };
                }
            }
        }
    }

    private void DetectEntryPoints(INamedTypeSymbol typeSymbol)
    {
        // Detect controllers
        if (IsController(typeSymbol))
        {
            var id = GetSymbolId(typeSymbol);
            if (_nodes.TryGetValue(id, out var node))
            {
                node.IsEntryPoint = true;
                _entryPoints.Add(id);
            }

            // Mark public methods of controllers as entry points
            foreach (var member in typeSymbol.GetMembers().OfType<IMethodSymbol>())
            {
                if (member.DeclaredAccessibility == Accessibility.Public &&
                    member.MethodKind == MethodKind.Ordinary)
                {
                    var methodId = GetSymbolId(member);
                    if (_nodes.TryGetValue(methodId, out var methodNode))
                    {
                        methodNode.IsEntryPoint = true;
                        _entryPoints.Add(methodId);
                    }
                }
            }
        }
    }

    private static bool IsController(INamedTypeSymbol type)
    {
        // Check if class name ends with Controller
        if (type.Name.EndsWith("Controller", StringComparison.OrdinalIgnoreCase))
            return true;

        // Check for controller base class
        var baseType = type.BaseType;
        while (baseType is not null)
        {
            if (baseType.Name.EndsWith("Controller", StringComparison.OrdinalIgnoreCase) ||
                baseType.ToDisplayString().Contains("Microsoft.AspNetCore.Mvc"))
                return true;
            baseType = baseType.BaseType;
        }

        // Check for ApiController attribute
        return type.GetAttributes().Any(a =>
            a.AttributeClass?.Name is "ApiControllerAttribute" or "ControllerAttribute");
    }

    private void AddTypeNode(INamedTypeSymbol symbol, NodeType nodeType, string filePath, Location location)
    {
        var id = GetSymbolId(symbol);
        if (_nodes.ContainsKey(id)) return; // partial class already added

        _nodes[id] = new GraphNode
        {
            Id = id,
            Name = symbol.Name,
            QualifiedName = GetQualifiedName(symbol),
            Type = nodeType,
            File = filePath,
            Line = GetLineNumber(location),
            Modifiers = GetTypeModifiers(symbol)
        };
    }

    private static readonly SymbolDisplayFormat MemberIdFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        memberOptions: SymbolDisplayMemberOptions.IncludeContainingType |
                       SymbolDisplayMemberOptions.IncludeParameters |
                       SymbolDisplayMemberOptions.IncludeType,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters
    );

    public static string GetSymbolId(ISymbol symbol)
    {
        // For types, FullyQualifiedFormat works well
        if (symbol is INamedTypeSymbol)
        {
            return symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat
                .WithGlobalNamespaceStyle(SymbolDisplayGlobalNamespaceStyle.Omitted));
        }

        // For methods, properties, fields, etc. — build a fully qualified ID with container
        return symbol.ToDisplayString(MemberIdFormat);
    }

    private static string GetQualifiedName(ISymbol symbol)
    {
        if (symbol is INamedTypeSymbol)
            return symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);

        return symbol.ToDisplayString(MemberIdFormat);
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

    private static List<string> GetModifiers(ISymbol symbol)
    {
        var mods = new List<string>();
        switch (symbol.DeclaredAccessibility)
        {
            case Accessibility.Public: mods.Add("Public"); break;
            case Accessibility.Private: mods.Add("Private"); break;
            case Accessibility.Protected: mods.Add("Protected"); break;
            case Accessibility.Internal: mods.Add("Friend"); break;
            case Accessibility.ProtectedOrInternal: mods.Add("Protected Friend"); break;
        }
        if (symbol.IsStatic) mods.Add("Shared");
        if (symbol.IsAbstract) mods.Add("MustOverride");
        if (symbol.IsOverride) mods.Add("Overrides");
        if (symbol.IsVirtual) mods.Add("Overridable");
        if (symbol.IsSealed) mods.Add("NotInheritable");
        return mods;
    }

    private static List<string> GetTypeModifiers(INamedTypeSymbol symbol)
    {
        var mods = GetModifiers(symbol);
        if (symbol.IsGenericType) mods.Add("Generic");
        return mods;
    }

    private static List<string> GetFieldModifiers(IFieldSymbol symbol)
    {
        var mods = GetModifiers(symbol);
        if (symbol.IsReadOnly) mods.Add("ReadOnly");
        if (symbol.IsConst) mods.Add("Const");
        return mods;
    }
}

internal static class MethodSymbolExtensions
{
    public static bool IsStatic(this IMethodSymbol method)
    {
        return method.IsStatic ||
               (method.ContainingType?.TypeKind == TypeKind.Module);
    }
}
