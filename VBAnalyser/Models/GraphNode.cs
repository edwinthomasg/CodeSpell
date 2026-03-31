using System.Text.Json.Serialization;

namespace VBAnalyser.Models;

public enum NodeType
{
    Class,
    Interface,
    Method,
    Constructor,
    Property,
    Field,
    Variable,
    Module,
    Structure,
    Enum
}

public sealed class GraphNode
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("qualified_name")]
    public required string QualifiedName { get; init; }

    [JsonPropertyName("type")]
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public required NodeType Type { get; init; }

    [JsonPropertyName("file")]
    public string? File { get; init; }

    [JsonPropertyName("line")]
    public int? Line { get; init; }

    [JsonPropertyName("is_entry_point")]
    public bool IsEntryPoint { get; set; }

    [JsonPropertyName("modifiers")]
    public List<string> Modifiers { get; init; } = [];

    [JsonPropertyName("containing_type")]
    public string? ContainingType { get; init; }
}
