namespace DeadCodeAnalyzer.Models;

public enum Confidence { High, Low }

public record DeadSymbol(
    string     Type,
    string     Name,
    string     File,
    int        Line,
    Confidence Confidence,
    string?    Detail   = null,
    string?    CalledBy = null
);

public class DeadCodeReport
{
    private readonly List<DeadSymbol> _items = new();

    public IReadOnlyList<DeadSymbol> DeadCode => _items;

    public void Add(DeadSymbol s) => _items.Add(s);

    public object ToSerializable() => new
    {
        deadCode = _items.Select(d => new
        {
            type       = d.Type,
            name       = d.Name,
            file       = d.File,
            line       = d.Line,
            confidence = d.Confidence.ToString(),
            detail     = d.Detail,
            calledBy   = d.CalledBy,
        }),
        summary = new
        {
            totalDead      = _items.Count,
            highConfidence = _items.Count(d => d.Confidence == Confidence.High),
            lowConfidence  = _items.Count(d => d.Confidence == Confidence.Low),
        }
    };
}
