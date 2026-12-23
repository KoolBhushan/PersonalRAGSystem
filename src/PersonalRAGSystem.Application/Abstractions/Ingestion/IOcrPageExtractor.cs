namespace PersonalRAGSystem.Application.Abstractions.Ingestion;

/// <summary>
/// Optional extension port for extracting text from image-only / scanned PDF pages via OCR.
/// </summary>
public interface IOcrPageExtractor
{
    Task<string?> TryExtractPageTextAsync(string filePath, int pageNumber, CancellationToken cancellationToken);
}
