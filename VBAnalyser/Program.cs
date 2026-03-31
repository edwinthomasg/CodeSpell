using VBAnalyser.Analysis;

// MSBuild must be registered before any Roslyn workspace types are loaded.
// This must happen in a separate method to avoid early JIT of workspace types.
AnalyzerService.RegisterMSBuild();

await RunAnalysisAsync(args);

static async Task RunAnalysisAsync(string[] args)
{
    if (args.Length == 0)
    {
        Console.WriteLine("VBAnalyser - VB.NET Static Dependency & Call Graph Analyser");
        Console.WriteLine();
        Console.WriteLine("Usage:");
        Console.WriteLine("  VBAnalyser <path-to-.vbproj-or-.sln> [output-directory]");
        Console.WriteLine();
        Console.WriteLine("Examples:");
        Console.WriteLine("  VBAnalyser MyProject.vbproj");
        Console.WriteLine("  VBAnalyser MySolution.sln ./output");
        Console.WriteLine();
        Console.WriteLine("Output:");
        Console.WriteLine("  <name>_analysis.json  - Full dependency graph in JSON");
        Console.WriteLine("  <name>_analysis.dot   - Graphviz DOT format for visualization");
        return;
    }

    var inputPath = Path.GetFullPath(args[0]);
    if (!File.Exists(inputPath))
    {
        Console.Error.WriteLine($"Error: File not found: {inputPath}");
        Environment.ExitCode = 1;
        return;
    }

    var outputDir = args.Length > 1 ? args[1] : null;

    try
    {
        var service = new AnalyzerService();
        await service.RunAsync(inputPath, outputDir);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Error: {ex.Message}");
        if (ex.InnerException is not null)
            Console.Error.WriteLine($"  Inner: {ex.InnerException.Message}");
        Environment.ExitCode = 1;
    }
}
