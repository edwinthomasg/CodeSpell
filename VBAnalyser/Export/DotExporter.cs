using System.Text;
using VBAnalyser.Models;

namespace VBAnalyser.Export;

public sealed class DotExporter
{
    public string Export(AnalysisResult result)
    {
        var sb = new StringBuilder();
        sb.AppendLine("digraph VBDependencyGraph {");
        sb.AppendLine("    rankdir=LR;");
        sb.AppendLine("    node [shape=box, style=filled, fontname=\"Helvetica\"];");
        sb.AppendLine("    edge [fontname=\"Helvetica\", fontsize=10];");
        sb.AppendLine();

        var entryPointIds = new HashSet<string>(result.EntryPoints, StringComparer.Ordinal);

        // Group nodes by file → class → members using subgraphs (clusters)
        var nodesByFile = result.Nodes
            .Where(n => n.File is not null)
            .GroupBy(n => n.File!);

        int clusterIndex = 0;
        foreach (var fileGroup in nodesByFile)
        {
            sb.AppendLine($"    subgraph cluster_{clusterIndex++} {{");
            sb.AppendLine($"        label=\"{EscapeDot(fileGroup.Key)}\";");
            sb.AppendLine("        style=dashed;");
            sb.AppendLine("        color=gray;");

            // Group by containing type within the file
            var typeNodes = fileGroup
                .Where(n => n.Type is NodeType.Class or NodeType.Interface or NodeType.Module
                            or NodeType.Structure or NodeType.Enum);
            var memberNodes = fileGroup
                .Where(n => n.ContainingType is not null);

            foreach (var typeNode in typeNodes)
            {
                var members = memberNodes.Where(m => m.ContainingType == typeNode.Id).ToList();

                if (members.Count > 0)
                {
                    sb.AppendLine($"        subgraph cluster_{clusterIndex++} {{");
                    sb.AppendLine($"            label=\"{EscapeDot(typeNode.Name)}\";");
                    sb.AppendLine("            style=solid;");
                    sb.AppendLine("            color=darkblue;");
                    sb.AppendLine("            fontcolor=darkblue;");

                    // Type node itself
                    WriteNode(sb, typeNode, entryPointIds, "            ");

                    // Member nodes
                    foreach (var member in members)
                    {
                        WriteNode(sb, member, entryPointIds, "            ");
                    }

                    sb.AppendLine("        }");
                }
                else
                {
                    WriteNode(sb, typeNode, entryPointIds, "        ");
                }
            }

            // Standalone nodes (no containing type, not a type node)
            foreach (var node in fileGroup.Where(n =>
                         n.ContainingType is null &&
                         n.Type is not (NodeType.Class or NodeType.Interface or NodeType.Module
                             or NodeType.Structure or NodeType.Enum)))
            {
                WriteNode(sb, node, entryPointIds, "        ");
            }

            sb.AppendLine("    }");
            sb.AppendLine();
        }

        // Nodes without a file
        foreach (var node in result.Nodes.Where(n => n.File is null))
        {
            WriteNode(sb, node, entryPointIds, "    ");
        }

        sb.AppendLine();

        // Edges
        foreach (var edge in result.Edges)
        {
            var style = GetEdgeStyle(edge.Type);
            sb.AppendLine($"    \"{EscapeDot(edge.Source)}\" -> \"{EscapeDot(edge.Target)}\" " +
                          $"[label=\"{edge.Label ?? edge.Type.ToString().ToLowerInvariant()}\"{style}];");
        }

        sb.AppendLine("}");
        return sb.ToString();
    }

    public async Task ExportToFileAsync(AnalysisResult result, string outputPath)
    {
        var dot = Export(result);
        await File.WriteAllTextAsync(outputPath, dot);
    }

    private static void WriteNode(StringBuilder sb, GraphNode node, HashSet<string> entryPointIds, string indent)
    {
        var color = GetNodeColor(node, entryPointIds);
        var shape = GetNodeShape(node);
        var label = node.Name;
        if (node.Type == NodeType.Method || node.Type == NodeType.Constructor)
            label += "()";

        sb.AppendLine($"{indent}\"{EscapeDot(node.Id)}\" [label=\"{EscapeDot(label)}\", " +
                      $"fillcolor=\"{color}\", shape={shape}];");
    }

    private static string GetNodeColor(GraphNode node, HashSet<string> entryPointIds)
    {
        if (entryPointIds.Contains(node.Id) || node.IsEntryPoint)
            return "#90EE90"; // green for entry points

        return node.Type switch
        {
            NodeType.Class => "#ADD8E6",      // light blue
            NodeType.Interface => "#E6E6FA",  // lavender
            NodeType.Module => "#B0C4DE",     // light steel blue
            NodeType.Method => "#87CEEB",     // sky blue
            NodeType.Constructor => "#87CEEB",
            NodeType.Property => "#D4E6F1",
            NodeType.Field => "#D5F5E3",
            NodeType.Variable => "#FDEBD0",   // light orange
            NodeType.Structure => "#D7BDE2",  // light purple
            NodeType.Enum => "#F9E79F",       // light yellow
            _ => "#ADD8E6"
        };
    }

    private static string GetNodeShape(GraphNode node)
    {
        return node.Type switch
        {
            NodeType.Interface => "ellipse",
            NodeType.Enum => "diamond",
            NodeType.Variable => "note",
            _ => "box"
        };
    }

    private static string GetEdgeStyle(EdgeType type)
    {
        return type switch
        {
            EdgeType.Inherits => ", style=bold, color=darkred",
            EdgeType.Implements => ", style=dashed, color=purple",
            EdgeType.Calls => ", color=blue",
            EdgeType.Injects => ", style=bold, color=darkgreen",
            EdgeType.Uses => ", style=dotted, color=gray",
            EdgeType.Returns => ", style=dashed, color=orange",
            EdgeType.Declares => ", style=dotted, color=brown",
            EdgeType.Reads => ", color=teal",
            EdgeType.Writes => ", color=red",
            _ => ""
        };
    }

    private static string EscapeDot(string value)
    {
        return value
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"")
            .Replace("\n", "\\n")
            .Replace("\r", "");
    }
}
