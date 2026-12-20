using System.Text;
using PersonalRAGSystem.Application.Abstractions.Ingestion;
using DomainDocumentFormat = PersonalRAGSystem.Domain.Enums.DocumentFormat;

namespace PersonalRAGSystem.Infrastructure.Ingestion;

/// <summary>
/// Extracts text and heading-based sections from plain text (.txt) and Markdown (.md) files.
/// </summary>
public sealed class PlainTextAndMarkdownExtractor : ITextExtractor
{
    public bool CanExtract(string filePath)
    {
        var ext = Path.GetExtension(filePath);
        return string.Equals(ext, ".txt", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".md", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".markdown", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<ExtractedDocument> ExtractAsync(string filePath, CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("Source document not found.", filePath);

        var ext = Path.GetExtension(filePath);
        var format = string.Equals(ext, ".txt", StringComparison.OrdinalIgnoreCase)
            ? DomainDocumentFormat.Text
            : DomainDocumentFormat.Markdown;

        var contentHash = await HashingHelper.ComputeFileSha256Async(filePath, cancellationToken);
        var content = await File.ReadAllTextAsync(filePath, cancellationToken);
        var fileName = Path.GetFileName(filePath);
        var title = Path.GetFileNameWithoutExtension(filePath);

        var segments = format == DomainDocumentFormat.Markdown
            ? ExtractMarkdownSections(content, ref title)
            : [new ExtractedSegment("Body", null, content)];

        var nonEmpty = segments.Where(s => !string.IsNullOrWhiteSpace(s.Text)).ToArray();

        return new ExtractedDocument(title, fileName, format, contentHash, nonEmpty);
    }

    private static List<ExtractedSegment> ExtractMarkdownSections(string markdown, ref string title)
    {
        var segments = new List<ExtractedSegment>();
        var currentSection = "Introduction";
        var buffer = new StringBuilder();
        var foundH1 = false;

        using var reader = new StringReader(markdown);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith('#'))
            {
                if (buffer.Length > 0)
                {
                    segments.Add(new ExtractedSegment(currentSection, null, buffer.ToString().Trim()));
                    buffer.Clear();
                }

                var headingText = trimmed.TrimStart('#', ' ').Trim();
                if (!string.IsNullOrWhiteSpace(headingText))
                {
                    if (!foundH1 && trimmed.StartsWith("# ", StringComparison.Ordinal))
                    {
                        title = headingText;
                        foundH1 = true;
                    }

                    currentSection = headingText;
                }
            }
            else
            {
                buffer.AppendLine(line);
            }
        }

        if (buffer.Length > 0)
        {
            segments.Add(new ExtractedSegment(currentSection, null, buffer.ToString().Trim()));
        }

        return segments;
    }
}
