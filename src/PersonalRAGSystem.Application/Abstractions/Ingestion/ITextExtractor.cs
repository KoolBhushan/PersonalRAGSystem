using PersonalRAGSystem.Domain.Enums;

namespace PersonalRAGSystem.Application.Abstractions.Ingestion;

/// <summary>
/// Represents an extracted section or page from a source document.
/// </summary>
public sealed record ExtractedSegment(
    string SectionReference,
    int? PageNumber,
    string Text);

/// <summary>
/// Result of extracting text and metadata from a source file.
/// </summary>
public sealed record ExtractedDocument(
    string Title,
    string FileName,
    DocumentFormat Format,
    string ContentHash,
    IReadOnlyList<ExtractedSegment> Segments,
    string? Author = null);

/// <summary>
/// Extracts structured text segments and metadata from supported document formats.
/// </summary>
public interface ITextExtractor
{
    bool CanExtract(string filePath);
    Task<ExtractedDocument> ExtractAsync(string filePath, CancellationToken cancellationToken);
}
