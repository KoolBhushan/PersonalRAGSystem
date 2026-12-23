using System.Text.RegularExpressions;
using PersonalRAGSystem.Application.Abstractions.Ingestion;
using UglyToad.PdfPig;
using DomainDocumentFormat = PersonalRAGSystem.Domain.Enums.DocumentFormat;

namespace PersonalRAGSystem.Infrastructure.Ingestion;

/// <summary>
/// Extracts per-page text segments from PDF documents using PdfPig with text normalization,
/// heading/section detection, metadata extraction, and optional OCR fallback.
/// </summary>
public sealed partial class PdfTextExtractor : ITextExtractor
{
    private readonly IOcrPageExtractor? _ocrPageExtractor;

    public PdfTextExtractor(IOcrPageExtractor? ocrPageExtractor = null)
    {
        _ocrPageExtractor = ocrPageExtractor;
    }

    public bool CanExtract(string filePath) =>
        string.Equals(Path.GetExtension(filePath), ".pdf", StringComparison.OrdinalIgnoreCase);

    public async Task<ExtractedDocument> ExtractAsync(string filePath, CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("Source PDF document not found.", filePath);

        var contentHash = await HashingHelper.ComputeFileSha256Async(filePath, cancellationToken);
        var fileName = Path.GetFileName(filePath);
        var title = Path.GetFileNameWithoutExtension(filePath);
        string? author = null;

        var rawPages = await Task.Run(() =>
        {
            var pages = new List<(int PageNumber, string RawText)>();
            using var pdf = PdfDocument.Open(filePath);

            if (!string.IsNullOrWhiteSpace(pdf.Information?.Title))
                title = pdf.Information.Title.Trim();

            if (!string.IsNullOrWhiteSpace(pdf.Information?.Author))
                author = pdf.Information.Author.Trim();

            foreach (var page in pdf.GetPages())
            {
                cancellationToken.ThrowIfCancellationRequested();
                pages.Add((page.Number, page.Text ?? string.Empty));
            }

            return pages;
        }, cancellationToken);

        var segments = new List<ExtractedSegment>(rawPages.Count);
        string? activeHeading = null;

        foreach (var (pageNumber, rawText) in rawPages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var text = NormalizePageText(rawText);

            if (string.IsNullOrWhiteSpace(text) && _ocrPageExtractor is not null)
            {
                var ocrText = await _ocrPageExtractor.TryExtractPageTextAsync(filePath, pageNumber, cancellationToken);
                text = NormalizePageText(ocrText ?? string.Empty);
            }

            if (string.IsNullOrWhiteSpace(text))
                continue;

            var detectedHeading = DetectSectionHeading(text);
            if (!string.IsNullOrWhiteSpace(detectedHeading))
                activeHeading = detectedHeading;

            var sectionRef = string.IsNullOrWhiteSpace(activeHeading)
                ? $"Page {pageNumber}"
                : $"{activeHeading} (p.{pageNumber})";

            segments.Add(new ExtractedSegment(sectionRef, pageNumber, text));
        }

        return new ExtractedDocument(title, fileName, DomainDocumentFormat.Pdf, contentHash, segments, author);
    }

    public static string NormalizePageText(string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
            return string.Empty;

        var unified = rawText.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

        // Rejoin words broken across line endings by soft/hard hyphens (e.g., "misin-\nterpret" -> "misinterpret")
        unified = HyphenatedLineBreakRegex().Replace(unified, "$1$2");

        // Collapse runs of spaces/tabs while keeping paragraph newlines
        unified = MultiSpaceRegex().Replace(unified, " ");
        unified = ExcessNewlinesRegex().Replace(unified, "\n\n");

        return unified.Trim();
    }

    public static string? DetectSectionHeading(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var chapterMatch = ChapterHeadingRegex().Match(text);
        if (chapterMatch.Success)
        {
            var heading = chapterMatch.Value.Trim();
            return heading.Length <= 80 ? heading : heading[..80].Trim();
        }

        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var line in lines.Take(3))
        {
            if (line.Length is >= 5 and <= 72 &&
                !line.EndsWith('.') &&
                SectionNumberRegex().IsMatch(line))
            {
                return line;
            }
        }

        return null;
    }

    [GeneratedRegex(@"([A-Za-z]{2,})-\s*\n\s*([a-z]{2,})", RegexOptions.CultureInvariant)]
    private static partial Regex HyphenatedLineBreakRegex();

    [GeneratedRegex(@"[ \t]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex MultiSpaceRegex();

    [GeneratedRegex(@"\n{3,}", RegexOptions.CultureInvariant)]
    private static partial Regex ExcessNewlinesRegex();

    [GeneratedRegex(@"\b(?:CHAPTER|Chapter|SECTION|Section)\s+\d+(?:\s*[:\-]\s*[^\r\n.]{3,60}|\s+[A-Z][^\r\n.]{3,50})", RegexOptions.CultureInvariant)]
    private static partial Regex ChapterHeadingRegex();

    [GeneratedRegex(@"^(?:\d+(?:\.\d+)*\s+[A-Z].*|[A-Z][A-Z0-9\s\-]{4,60})$", RegexOptions.CultureInvariant)]
    private static partial Regex SectionNumberRegex();
}
