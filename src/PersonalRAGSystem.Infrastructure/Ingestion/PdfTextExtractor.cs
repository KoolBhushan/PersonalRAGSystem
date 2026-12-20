using PersonalRAGSystem.Application.Abstractions.Ingestion;
using UglyToad.PdfPig;
using DomainDocumentFormat = PersonalRAGSystem.Domain.Enums.DocumentFormat;

namespace PersonalRAGSystem.Infrastructure.Ingestion;

/// <summary>
/// Extracts per-page text segments from PDF documents using PdfPig.
/// </summary>
public sealed class PdfTextExtractor : ITextExtractor
{
    public bool CanExtract(string filePath) =>
        string.Equals(Path.GetExtension(filePath), ".pdf", StringComparison.OrdinalIgnoreCase);

    public async Task<ExtractedDocument> ExtractAsync(string filePath, CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("Source PDF document not found.", filePath);

        var contentHash = await HashingHelper.ComputeFileSha256Async(filePath, cancellationToken);
        var fileName = Path.GetFileName(filePath);
        var title = Path.GetFileNameWithoutExtension(filePath);

        var segments = await Task.Run(() =>
        {
            var pages = new List<ExtractedSegment>();
            using var pdf = PdfDocument.Open(filePath);

            if (!string.IsNullOrWhiteSpace(pdf.Information?.Title))
                title = pdf.Information.Title.Trim();

            foreach (var page in pdf.GetPages())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var text = page.Text?.Trim();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    pages.Add(new ExtractedSegment($"Page {page.Number}", page.Number, text));
                }
            }

            return pages;
        }, cancellationToken);

        return new ExtractedDocument(title, fileName, DomainDocumentFormat.Pdf, contentHash, segments);
    }
}
