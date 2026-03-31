using System.Text.Json.Serialization;

namespace VBAnalyser.Models;

public sealed class AnalysisResult
{
    [JsonPropertyName("metadata")]
    public required AnalysisMetadata Metadata { get; init; }

    [JsonPropertyName("summary")]
    public AnalysisSummary Summary => new()
    {
        TotalNodes = Nodes.Count,
        TotalEdges = Edges.Count
    };

    [JsonPropertyName("nodes")]
    public List<GraphNode> Nodes { get; init; } = [];

    [JsonPropertyName("edges")]
    public List<GraphEdge> Edges { get; init; } = [];

    [JsonPropertyName("entry_points")]
    public List<string> EntryPoints { get; init; } = [];

    [JsonPropertyName("class_hierarchy")]
    public List<ClassHierarchyEntry> ClassHierarchy { get; init; } = [];
}

public sealed class AnalysisMetadata
{
    [JsonPropertyName("project_path")]
    public required string ProjectPath { get; init; }

    [JsonPropertyName("language")]
    public string Language => "vb";

    [JsonPropertyName("analysis_mode")]
    public string AnalysisMode => "dependency_graph";

    [JsonPropertyName("generated_at")]
    public string GeneratedAt { get; init; } = DateTime.UtcNow.ToString("o");
}

public sealed class AnalysisSummary
{
    [JsonPropertyName("total_nodes")]
    public int TotalNodes { get; init; }

    [JsonPropertyName("total_edges")]
    public int TotalEdges { get; init; }
}

public sealed class ClassHierarchyEntry
{
    [JsonPropertyName("class")]
    public required string ClassName { get; init; }

    [JsonPropertyName("base_class")]
    public string? BaseClass { get; init; }

    [JsonPropertyName("interfaces")]
    public List<string> Interfaces { get; init; } = [];
}
