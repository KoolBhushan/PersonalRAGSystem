using PersonalRAGSystem.Application.Abstractions.Ingestion;
using PersonalRAGSystem.Domain.Entities;
using PersonalRAGSystem.Domain.ValueObjects;

namespace PersonalRAGSystem.Application.Abstractions.Ingestion;

/// <summary>
/// Splits extracted document segments into bounded, metadata-preserving chunks.
/// </summary>
public interface IDocumentChunker
{
    IReadOnlyList<DocumentChunk> Chunk(
        Guid documentId,
        IReadOnlyList<ExtractedSegment> segments,
        ChunkingOptions options);
}
