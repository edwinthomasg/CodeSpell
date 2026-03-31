using Microsoft.Build.Locator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.MSBuild;
using VBAnalyser.Export;
using VBAnalyser.Models;

namespace VBAnalyser.Analysis;

/// <summary>
/// Top-level orchestrator: loads workspace, runs extraction and graph building,
/// then exports results to JSON and DOT formats.
/// </summary>
public sealed class AnalyzerService
{
    public static void RegisterMSBuild()
    {
        if (!MSBuildLocator.IsRegistered)
        {
            var instance = MSBuildLocator.QueryVisualStudioInstances()
                .OrderByDescending(i => i.Version)
                .FirstOrDefault();

            if (instance is null)
                throw new InvalidOperationException(
                    "No MSBuild instance found. Ensure the .NET SDK is installed.");

            MSBuildLocator.RegisterInstance(instance);
            Console.WriteLine($"[MSBuild] Registered: {instance.Name} v{instance.Version}");
        }
    }

    public async Task<AnalysisResult> AnalyzeAsync(string inputPath)
    {
        var projectRoot = Path.GetDirectoryName(Path.GetFullPath(inputPath))!;

        using var workspace = MSBuildWorkspace.Create();
        workspace.RegisterWorkspaceFailedHandler(args =>
        {
            if (args.Diagnostic.Kind == WorkspaceDiagnosticKind.Failure)
                Console.Error.WriteLine($"[Workspace] {args.Diagnostic.Message}");
        });

        var projects = new List<Project>();

        if (inputPath.EndsWith(".sln", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine($"[Loading] Solution: {inputPath}");
            var solution = await workspace.OpenSolutionAsync(inputPath);
            projects.AddRange(solution.Projects
                .Where(p => p.Language == LanguageNames.VisualBasic));
            projectRoot = Path.GetDirectoryName(Path.GetFullPath(inputPath))!;
            Console.WriteLine($"[Found] {projects.Count} VB.NET project(s) in solution");
        }
        else if (inputPath.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine($"[Loading] Project: {inputPath}");
            var project = await workspace.OpenProjectAsync(inputPath);
            projects.Add(project);
        }
        else
        {
            throw new ArgumentException(
                $"Unsupported file type. Expected .sln or .vbproj, got: {Path.GetExtension(inputPath)}");
        }

        // Phase 1: Extract symbols (nodes)
        Console.WriteLine("[Phase 1] Extracting symbols...");
        var extractor = new SymbolExtractor(projectRoot);
        foreach (var project in projects)
        {
            await extractor.ExtractFromProjectAsync(project);
        }
        Console.WriteLine($"[Extracted] {extractor.Nodes.Count} nodes, {extractor.EntryPoints.Count} entry points");

        // Phase 2: Build edges
        Console.WriteLine("[Phase 2] Building dependency graph...");
        var graphBuilder = new GraphBuilder(extractor.Nodes, projectRoot);
        foreach (var project in projects)
        {
            await graphBuilder.BuildFromProjectAsync(project);
        }
        Console.WriteLine($"[Built] {graphBuilder.Edges.Count} edges, {graphBuilder.ClassHierarchy.Count} hierarchy entries");

        // Assemble result
        return new AnalysisResult
        {
            Metadata = new AnalysisMetadata
            {
                ProjectPath = Path.GetFullPath(inputPath)
            },
            Nodes = [.. extractor.Nodes.Values],
            Edges = [.. graphBuilder.Edges],
            EntryPoints = [.. extractor.EntryPoints],
            ClassHierarchy = [.. graphBuilder.ClassHierarchy]
        };
    }

    public async Task RunAsync(string inputPath, string? outputDir = null)
    {
        var result = await AnalyzeAsync(inputPath);

        outputDir ??= Path.GetDirectoryName(Path.GetFullPath(inputPath))!;
        Directory.CreateDirectory(outputDir);

        var baseName = Path.GetFileNameWithoutExtension(inputPath);
        var jsonPath = Path.Combine(outputDir, $"{baseName}_analysis.json");
        var dotPath = Path.Combine(outputDir, $"{baseName}_analysis.dot");

        // Export JSON
        Console.WriteLine("[Phase 3] Exporting JSON...");
        var jsonExporter = new JsonExporter();
        await jsonExporter.ExportToFileAsync(result, jsonPath);
        Console.WriteLine($"[Output] JSON: {jsonPath}");

        // Export DOT
        Console.WriteLine("[Phase 4] Exporting DOT...");
        var dotExporter = new DotExporter();
        await dotExporter.ExportToFileAsync(result, dotPath);
        Console.WriteLine($"[Output] DOT: {dotPath}");

        // Summary
        Console.WriteLine();
        Console.WriteLine("=== Analysis Summary ===");
        Console.WriteLine($"  Nodes: {result.Summary.TotalNodes}");
        Console.WriteLine($"  Edges: {result.Summary.TotalEdges}");
        Console.WriteLine($"  Entry Points: {result.EntryPoints.Count}");
        Console.WriteLine($"  Class Hierarchy Entries: {result.ClassHierarchy.Count}");
        Console.WriteLine();

        // Breakdown by type
        var nodesByType = result.Nodes.GroupBy(n => n.Type)
            .OrderBy(g => g.Key.ToString());
        Console.WriteLine("  Node breakdown:");
        foreach (var group in nodesByType)
            Console.WriteLine($"    {group.Key}: {group.Count()}");

        var edgesByType = result.Edges.GroupBy(e => e.Type)
            .OrderBy(g => g.Key.ToString());
        Console.WriteLine("  Edge breakdown:");
        foreach (var group in edgesByType)
            Console.WriteLine($"    {group.Key}: {group.Count()}");
    }
}
