using PersonalRAGSystem.Application.Abstractions.Ingestion;
using PersonalRAGSystem.Domain.Entities;
using PersonalRAGSystem.Domain.ValueObjects;

namespace PersonalRAGSystem.Infrastructure.Ingestion;

/// <summary>
/// Splits extracted segments into overlapping bounded chunks while preserving section and page metadata.
/// </summary>
public sealed class SlidingWindowDocumentChunker : IDocumentChunker
{
    public IReadOnlyList<DocumentChunk> Chunk(
        Guid documentId,
        IReadOnlyList<ExtractedSegment> segments,
        ChunkingOptions options)
    {
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(options);

        var chunks = new List<DocumentChunk>();
        var chunkIndex = 0;

        foreach (var segment in segments)
        {
            var text = segment.Text?.Trim();
            if (string.IsNullOrWhiteSpace(text))
                continue;

            if (text.Length <= options.MaxCharacters)
            {
                chunks.Add(DocumentChunk.Create(
                    documentId,
                    chunkIndex++,
                    segment.SectionReference,
                    segment.PageNumber,
                    text));
                continue;
            }

            var start = 0;
            while (start < text.Length)
            {
                var remaining = text.Length - start;
                var length = Math.Min(options.MaxCharacters, remaining);

                if (start + length < text.Length)
                {
                    var lastBreak = text.LastIndexOfAny(['\n', '.', ' '], start + length - 1, Math.Min(length, 150));
                    if (lastBreak > start + (options.MaxCharacters / 2))
                    {
                        length = lastBreak - start + 1;
                    }
                }

                var slice = text.Substring(start, length).Trim();
                if (!string.IsNullOrWhiteSpace(slice))
                {
                    chunks.Add(DocumentChunk.Create(
                        documentId,
                        chunkIndex++,
                        segment.SectionReference,
                        segment.PageNumber,
                        slice));
                }

                if (start + length >= text.Length)
                    break;

                start = Math.Max(start + 1, start + length - options.OverlapCharacters);
            }
        }

        return chunks;
    }
}
