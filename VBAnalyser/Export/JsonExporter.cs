using System.Text.Json;
using System.Text.Json.Serialization;
using VBAnalyser.Models;

namespace VBAnalyser.Export;

public sealed class JsonExporter
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public string Export(AnalysisResult result)
    {
        return JsonSerializer.Serialize(result, SerializerOptions);
    }

    public async Task ExportToFileAsync(AnalysisResult result, string outputPath)
    {
        var json = Export(result);
        await File.WriteAllTextAsync(outputPath, json);
    }
}
