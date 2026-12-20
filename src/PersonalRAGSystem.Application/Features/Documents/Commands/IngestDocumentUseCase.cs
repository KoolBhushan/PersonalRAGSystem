using PersonalRAGSystem.Application.Abstractions.AI;
using PersonalRAGSystem.Application.Abstractions.Ingestion;
using PersonalRAGSystem.Application.Abstractions.Persistence;
using PersonalRAGSystem.Application.Abstractions.Time;
using PersonalRAGSystem.Application.Abstractions.VectorStore;
using PersonalRAGSystem.Domain.Entities;
using PersonalRAGSystem.Domain.ValueObjects;

namespace PersonalRAGSystem.Application.Features.Documents.Commands;

/// <summary>
/// Ingests or re-indexes a document: extracts text, chunks with metadata, embeds, persists, and updates the vector store.
/// </summary>
public sealed class IngestDocumentUseCase
{
    private readonly IDocumentRepository _documentRepository;
    private readonly IVectorStore _vectorStore;
    private readonly IEnumerable<ITextExtractor> _extractors;
    private readonly IDocumentChunker _chunker;
    private readonly IEmbeddingService _embeddingService;
    private readonly IDateTimeProvider _dateTimeProvider;

    public IngestDocumentUseCase(
        IDocumentRepository documentRepository,
        IVectorStore vectorStore,
        IEnumerable<ITextExtractor> extractors,
        IDocumentChunker chunker,
        IEmbeddingService embeddingService,
        IDateTimeProvider dateTimeProvider)
    {
        _documentRepository = documentRepository;
        _vectorStore = vectorStore;
        _extractors = extractors;
        _chunker = chunker;
        _embeddingService = embeddingService;
        _dateTimeProvider = dateTimeProvider;
    }

    public async Task<IngestDocumentResult> ExecuteAsync(
        IngestDocumentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.FilePath))
            throw new ArgumentException("FilePath is required.", nameof(command));

        var normalizedPath = command.FilePath.Trim();
        var extractor = _extractors.FirstOrDefault(e => e.CanExtract(normalizedPath))
            ?? throw new NotSupportedException($"No text extractor is registered for file '{Path.GetFileName(normalizedPath)}'.");

        var extracted = await extractor.ExtractAsync(normalizedPath, cancellationToken);
        var now = _dateTimeProvider.UtcNow;

        var existing = await _documentRepository.GetBySourcePathAsync(normalizedPath, cancellationToken);
        var isNew = existing is null;

        if (existing is not null &&
            !command.ForceReindex &&
            string.Equals(existing.ContentHash, extracted.ContentHash, StringComparison.Ordinal))
        {
            if (command.AllowedRoles is not null)
            {
                existing.UpdateAccessRoles(command.AllowedRoles);
                await _documentRepository.UpdateAsync(existing, cancellationToken);
            }

            return new IngestDocumentResult(existing.Id, existing.Title, existing.Chunks.Count, WasSkippedUnchanged: true);
        }

        var document = existing ?? KnowledgeDocument.Create(
            extracted.Title,
            extracted.FileName,
            normalizedPath,
            extracted.Format,
            extracted.ContentHash,
            command.AllowedRoles,
            now);

        if (!isNew && command.AllowedRoles is not null)
        {
            document.UpdateAccessRoles(command.AllowedRoles);
        }

        try
        {
            var chunkingOptions = command.ChunkingOptions ?? ChunkingOptions.Default;
            var chunks = _chunker.Chunk(document.Id, extracted.Segments, chunkingOptions);
            if (chunks.Count == 0)
                throw new InvalidOperationException("Document produced no extractable text chunks.");

            var embeddings = await _embeddingService.GenerateEmbeddingsAsync(
                chunks.Select(c => c.Content).ToArray(),
                cancellationToken);

            if (embeddings.Count != chunks.Count)
                throw new InvalidOperationException("Embedding count did not match chunk count.");

            document.ReplaceChunks(chunks, extracted.ContentHash, now);

            if (isNew)
                await _documentRepository.AddAsync(document, cancellationToken);
            else
                await _documentRepository.UpdateAsync(document, cancellationToken);

            var vectorRecords = chunks
                .Select((chunk, index) => new VectorRecord(
                    chunk.Id,
                    document.Id,
                    document.Title,
                    chunk.SectionReference,
                    chunk.PageNumber,
                    chunk.Content,
                    embeddings[index]))
                .ToArray();

            await _vectorStore.ReplaceDocumentVectorsAsync(document.Id, vectorRecords, cancellationToken);

            return new IngestDocumentResult(document.Id, document.Title, chunks.Count, WasSkippedUnchanged: false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (!isNew)
        {
            document.MarkFailed(ex.Message);
            await _documentRepository.UpdateAsync(document, cancellationToken);
            throw;
        }
    }
}
