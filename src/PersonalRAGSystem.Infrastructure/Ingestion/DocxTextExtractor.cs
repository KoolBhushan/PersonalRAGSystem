using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using PersonalRAGSystem.Application.Abstractions.Ingestion;
using DomainDocumentFormat = PersonalRAGSystem.Domain.Enums.DocumentFormat;

namespace PersonalRAGSystem.Infrastructure.Ingestion;

/// <summary>
/// Extracts heading-grouped text segments from Word (.docx) documents using OpenXML.
/// </summary>
public sealed class DocxTextExtractor : ITextExtractor
{
    public bool CanExtract(string filePath) =>
        string.Equals(Path.GetExtension(filePath), ".docx", StringComparison.OrdinalIgnoreCase);

    public async Task<ExtractedDocument> ExtractAsync(string filePath, CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("Source DOCX document not found.", filePath);

        var contentHash = await HashingHelper.ComputeFileSha256Async(filePath, cancellationToken);
        var fileName = Path.GetFileName(filePath);
        var title = Path.GetFileNameWithoutExtension(filePath);

        var segments = await Task.Run(() =>
        {
            var result = new List<ExtractedSegment>();
            using var doc = WordprocessingDocument.Open(filePath, false);

            var coreTitle = doc.PackageProperties.Title;
            if (!string.IsNullOrWhiteSpace(coreTitle))
                title = coreTitle.Trim();

            var body = doc.MainDocumentPart?.Document?.Body;
            if (body is null)
                return result;

            var currentSection = "Document Body";
            var buffer = new StringBuilder();

            foreach (var paragraph in body.Elements<Paragraph>())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var text = paragraph.InnerText?.Trim();
                if (string.IsNullOrWhiteSpace(text))
                    continue;

                var styleId = paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value;
                if (styleId is not null && styleId.StartsWith("Heading", StringComparison.OrdinalIgnoreCase))
                {
                    if (buffer.Length > 0)
                    {
                        result.Add(new ExtractedSegment(currentSection, null, buffer.ToString().Trim()));
                        buffer.Clear();
                    }

                    currentSection = text;
                }
                else
                {
                    buffer.AppendLine(text);
                }
            }

            if (buffer.Length > 0)
            {
                result.Add(new ExtractedSegment(currentSection, null, buffer.ToString().Trim()));
            }

            return result;
        }, cancellationToken);

        return new ExtractedDocument(title, fileName, DomainDocumentFormat.Docx, contentHash, segments);
    }
}
