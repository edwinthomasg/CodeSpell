// ============================================================
//  Program.cs  — Entry point
//
//  FIX: Previously used workspace.CurrentSolution which can be
//  out of sync with the compilation. Now uses
//  project.Solution to guarantee the solution snapshot
//  matches the compilation exactly — required for SymbolFinder.
// ============================================================
using DeadCodeAnalyzer.Analysis;
using Microsoft.Build.Locator;
using Microsoft.CodeAnalysis.MSBuild;
using System.Text.Json;
using System.Text.Json.Serialization;

MSBuildLocator.RegisterDefaults();

if (args.Length == 0)
{
    Console.Error.WriteLine("[ERROR] Usage: DeadCodeAnalyzer <path-to-.vbproj>");
    Environment.Exit(1);
}

var vbprojPath = args[0];
if (!File.Exists(vbprojPath))
{
    Console.Error.WriteLine($"[ERROR] Project file not found: {vbprojPath}");
    Environment.Exit(1);
}

Console.Error.WriteLine($"[INFO] Loading project: {vbprojPath}");

var props = new Dictionary<string, string>
{
    ["DocumentationMode"] = "Diagnose"
};

using var workspace = MSBuildWorkspace.Create(props);

workspace.WorkspaceFailed += (_, e) =>
    Console.Error.WriteLine($"[WARN] Workspace: {e.Diagnostic.Message}");

var project = await workspace.OpenProjectAsync(vbprojPath);

// FIX: use project.Solution (the snapshot that matches this project's
// compilation exactly) instead of workspace.CurrentSolution.
// workspace.CurrentSolution can drift if the workspace is modified.
var solution    = project.Solution;
var compilation = await project.GetCompilationAsync()
    ?? throw new InvalidOperationException("Compilation returned null.");

Console.Error.WriteLine($"[INFO] Loaded. Trees: {compilation.SyntaxTrees.Count()}");

// Print any compilation diagnostics so the user can see resolution errors
var errors = compilation.GetDiagnostics()
    .Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
    .Take(10)
    .ToList();
if (errors.Any())
{
    Console.Error.WriteLine($"[WARN] Compilation has {errors.Count} error(s) — symbol resolution may be incomplete:");
    foreach (var e in errors)
        Console.Error.WriteLine($"[WARN]   {e.Id}: {e.GetMessage()} @ {e.Location.GetLineSpan().Path}:{e.Location.GetLineSpan().StartLinePosition.Line + 1}");
}

var report = await DeadCodeEngine.RunAsync(solution, compilation);

var opts = new JsonSerializerOptions
{
    WriteIndented          = true,
    PropertyNamingPolicy   = JsonNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    Converters             = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
};

Console.WriteLine(JsonSerializer.Serialize(report.ToSerializable(), opts));
