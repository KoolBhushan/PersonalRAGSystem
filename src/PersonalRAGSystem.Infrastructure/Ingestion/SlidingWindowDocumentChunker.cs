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
                    var minBreakPos = start + (options.MaxCharacters / 2);
                    var searchStart = Math.Min(text.Length - 1, start + length - 1);
                    var searchCount = Math.Min(length, 240);

                    // Prefer paragraph break -> newline -> sentence end -> whitespace
                    var paraBreak = text.LastIndexOf("\n\n", searchStart, searchCount, StringComparison.Ordinal);
                    if (paraBreak > minBreakPos)
                    {
                        length = paraBreak - start + 2;
                    }
                    else
                    {
                        var lastBreak = text.LastIndexOfAny(['\n', '.', '!', '?', ' '], searchStart, searchCount);
                        if (lastBreak > minBreakPos)
                        {
                            length = lastBreak - start + 1;
                        }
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
