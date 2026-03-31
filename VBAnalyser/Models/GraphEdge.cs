using System.Text.Json.Serialization;

namespace VBAnalyser.Models;

public enum EdgeType
{
    Inherits,
    Implements,
    Calls,
    Injects,
    Uses,
    Declares,
    Reads,
    Writes,
    Returns
}

public sealed class GraphEdge
{
    [JsonPropertyName("source")]
    public required string Source { get; init; }

    [JsonPropertyName("target")]
    public required string Target { get; init; }

    [JsonPropertyName("type")]
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public required EdgeType Type { get; init; }

    [JsonPropertyName("label")]
    public string? Label { get; init; }

    [JsonPropertyName("file")]
    public string? File { get; init; }

    [JsonPropertyName("line")]
    public int? Line { get; init; }
}
