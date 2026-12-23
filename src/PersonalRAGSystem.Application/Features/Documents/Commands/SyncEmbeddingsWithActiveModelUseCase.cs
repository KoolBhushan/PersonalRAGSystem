using PersonalRAGSystem.Application.Abstractions.AI;
using PersonalRAGSystem.Application.Abstractions.Persistence;
using PersonalRAGSystem.Application.Abstractions.Time;
using PersonalRAGSystem.Application.Abstractions.VectorStore;
using PersonalRAGSystem.Domain.Entities;
using PersonalRAGSystem.Domain.Enums;
using PersonalRAGSystem.Domain.ValueObjects;

namespace PersonalRAGSystem.Application.Features.Documents.Commands;

public sealed record SyncEmbeddingsResult(
    int CheckedDocuments,
    int MismatchedDocuments,
    int ReindexedDocuments,
    IReadOnlyList<string> FailedDocuments);

/// <summary>
/// Detects documents indexed with a previous embedding configuration and atomically re-embeds them
/// for the active embedding model while preserving document metadata and access permissions.
/// </summary>
public sealed class SyncEmbeddingsWithActiveModelUseCase
{
    private readonly IDocumentRepository _documentRepository;
    private readonly IVectorStore _vectorStore;
    private readonly IEmbeddingService _embeddingService;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly IUnitOfWork? _unitOfWork;

    public SyncEmbeddingsWithActiveModelUseCase(
        IDocumentRepository documentRepository,
        IVectorStore vectorStore,
        IEmbeddingService embeddingService,
        IDateTimeProvider dateTimeProvider,
        IUnitOfWork? unitOfWork = null)
    {
        _documentRepository = documentRepository;
        _vectorStore = vectorStore;
        _embeddingService = embeddingService;
        _dateTimeProvider = dateTimeProvider;
        _unitOfWork = unitOfWork;
    }

    public async Task<SyncEmbeddingsResult> ExecuteAsync(CancellationToken cancellationToken)
    {
        var active = _embeddingService.GetActiveModelDescriptor();
        var allDocs = await _documentRepository.ListAllAsync(cancellationToken);

        var mismatchedIds = allDocs
            .Where(d => d.Status == DocumentStatus.Indexed &&
                        d.HasEmbeddingMismatch(active.Provider, active.ModelName, active.ModelVersion, active.Dimensions))
            .Select(d => d.Id)
            .ToArray();

        if (mismatchedIds.Length == 0)
            return new SyncEmbeddingsResult(allDocs.Count, 0, 0, []);

        var reindexed = 0;
        var failures = new List<string>();

        foreach (var docId in mismatchedIds)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var doc = await _documentRepository.GetByIdAsync(docId, cancellationToken);
            if (doc is null || doc.Chunks.Count == 0)
                continue;

            try
            {
                doc.MarkRequiresReindex();
                await _documentRepository.UpdateAsync(doc, cancellationToken);

                var orderedChunks = doc.Chunks.OrderBy(c => c.ChunkIndex).ToArray();
                var embeddings = await _embeddingService.GenerateEmbeddingsAsync(
                    orderedChunks.Select(c => c.Content).ToArray(),
                    cancellationToken);

                if (embeddings.Count != orderedChunks.Length)
                    throw new InvalidOperationException("Embedding count did not match chunk count.");

                var now = _dateTimeProvider.UtcNow;
                var dimensions = embeddings.Count > 0 ? embeddings[0].Length : (active.Dimensions ?? 0);
                var metadata = new EmbeddingMetadata(
                    active.Provider,
                    active.ModelName,
                    active.ModelVersion,
                    dimensions,
                    active.ConfigKey,
                    now);

                // Recreate chunk instances with same content/metadata or reuse existing chunk IDs cleanly.
                var refreshedChunks = orderedChunks
                    .Select(c => DocumentChunk.Create(doc.Id, c.ChunkIndex, c.SectionReference, c.PageNumber, c.Content))
                    .ToArray();

                var vectorRecords = refreshedChunks
                    .Select((chunk, idx) => new VectorRecord(
                        chunk.Id,
                        doc.Id,
                        doc.Title,
                        chunk.SectionReference,
                        chunk.PageNumber,
                        chunk.Content,
                        embeddings[idx],
                        active.ConfigKey,
                        embeddings[idx].Length))
                    .ToArray();

                async Task PersistSyncAsync(CancellationToken ct)
                {
                    doc.ReplaceChunks(refreshedChunks, doc.ContentHash, now, metadata);
                    await _documentRepository.UpdateAsync(doc, ct);
                    await _vectorStore.ReplaceDocumentVectorsAsync(doc.Id, vectorRecords, ct);
                }

                if (_unitOfWork is not null)
                    await _unitOfWork.ExecuteInTransactionAsync(PersistSyncAsync, cancellationToken);
                else
                    await PersistSyncAsync(cancellationToken);

                reindexed++;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                failures.Add($"{doc.FileName}: {ex.Message}");
            }
        }

        return new SyncEmbeddingsResult(allDocs.Count, mismatchedIds.Length, reindexed, failures);
    }
}
