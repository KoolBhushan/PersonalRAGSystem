using System.Text;
using System.Text.Json;
using PersonalRAGSystem.Application.Abstractions.Ingestion;
using DomainDocumentFormat = PersonalRAGSystem.Domain.Enums.DocumentFormat;

namespace PersonalRAGSystem.Infrastructure.Ingestion;

/// <summary>
/// Extracts structured key/value segments from JSON (.json) documents.
/// </summary>
public sealed class JsonTextExtractor : ITextExtractor
{
    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public bool CanExtract(string filePath) =>
        string.Equals(Path.GetExtension(filePath), ".json", StringComparison.OrdinalIgnoreCase);

    public async Task<ExtractedDocument> ExtractAsync(string filePath, CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("Source JSON document not found.", filePath);

        var contentHash = await HashingHelper.ComputeFileSha256Async(filePath, cancellationToken);
        var rawJson = await File.ReadAllTextAsync(filePath, cancellationToken);
        var fileName = Path.GetFileName(filePath);
        var title = Path.GetFileNameWithoutExtension(filePath);

        using var jsonDoc = JsonDocument.Parse(rawJson, ParseOptions);
        var segments = ExtractSegments(jsonDoc.RootElement, cancellationToken);

        return new ExtractedDocument(title, fileName, DomainDocumentFormat.Json, contentHash, segments);
    }

    private static List<ExtractedSegment> ExtractSegments(JsonElement root, CancellationToken cancellationToken)
    {
        var segments = new List<ExtractedSegment>();

        switch (root.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in root.EnumerateObject())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (prop.Value.ValueKind == JsonValueKind.Array)
                    {
                        ExtractArraySegments(prop.Value, prop.Name, segments, cancellationToken);
                    }
                    else
                    {
                        var sb = new StringBuilder();
                        FlattenElement(prop.Value, prop.Name, sb);
                        var text = sb.ToString().Trim();
                        if (!string.IsNullOrWhiteSpace(text))
                            segments.Add(new ExtractedSegment(prop.Name, null, text));
                    }
                }
                break;

            case JsonValueKind.Array:
                ExtractArraySegments(root, null, segments, cancellationToken);
                break;

            default:
                var scalar = root.ToString();
                if (!string.IsNullOrWhiteSpace(scalar))
                    segments.Add(new ExtractedSegment("Value", null, scalar));
                break;
        }

        return segments;
    }

    private static void ExtractArraySegments(
        JsonElement array,
        string? parentName,
        List<ExtractedSegment> segments,
        CancellationToken cancellationToken)
    {
        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var itemLabel = TryGetItemLabel(item, index);
            var sectionName = string.IsNullOrWhiteSpace(parentName)
                ? itemLabel
                : $"{parentName}: {itemLabel}";

            var sb = new StringBuilder();
            FlattenElement(item, itemLabel, sb);
            var text = sb.ToString().Trim();
            if (!string.IsNullOrWhiteSpace(text))
                segments.Add(new ExtractedSegment(sectionName, null, text));

            index++;
        }
    }

    private static string TryGetItemLabel(JsonElement item, int index)
    {
        if (item.ValueKind == JsonValueKind.Object)
        {
            foreach (var candidate in new[] { "title", "name", "body", "id", "key" })
            {
                if (item.TryGetProperty(candidate, out var prop))
                {
                    if (prop.ValueKind == JsonValueKind.String)
                    {
                        var val = prop.GetString();
                        if (!string.IsNullOrWhiteSpace(val))
                            return val.Length > 80 ? string.Concat(val.AsSpan(0, 77), "...") : val.Trim();
                    }
                    else if (prop.ValueKind == JsonValueKind.Number)
                    {
                        return prop.ToString();
                    }
                }
            }
        }

        return $"Item {index + 1}";
    }

    private static void FlattenElement(JsonElement element, string prefix, StringBuilder sb)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                {
                    FlattenElement(prop.Value, $"{prefix}.{prop.Name}", sb);
                }
                break;

            case JsonValueKind.Array:
                var idx = 0;
                foreach (var item in element.EnumerateArray())
                {
                    FlattenElement(item, $"{prefix}[{idx}]", sb);
                    idx++;
                }
                break;

            case JsonValueKind.String:
                var str = element.GetString();
                if (!string.IsNullOrWhiteSpace(str))
                    sb.AppendLine($"{prefix}: {str}");
                break;

            case JsonValueKind.Number:
            case JsonValueKind.True:
            case JsonValueKind.False:
                sb.AppendLine($"{prefix}: {element}");
                break;
        }
    }
}
