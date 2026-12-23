using System.Diagnostics;
using PersonalRAGSystem.Application.Abstractions.AI;
using PersonalRAGSystem.Application.Abstractions.Diagnostics;
using PersonalRAGSystem.Application.Abstractions.Ingestion;
using PersonalRAGSystem.Application.Abstractions.Persistence;
using PersonalRAGSystem.Application.Abstractions.Time;
using PersonalRAGSystem.Application.Abstractions.VectorStore;
using PersonalRAGSystem.Domain.Entities;
using PersonalRAGSystem.Domain.Enums;
using PersonalRAGSystem.Domain.ValueObjects;

namespace PersonalRAGSystem.Application.Features.Documents.Commands;

/// <summary>
/// Ingests or re-indexes a document: extracts text, chunks with metadata, embeds, and atomically persists document, chunks, and vectors.
/// </summary>
public sealed class IngestDocumentUseCase
{
    private readonly IDocumentRepository _documentRepository;
    private readonly IVectorStore _vectorStore;
    private readonly IEnumerable<ITextExtractor> _extractors;
    private readonly IDocumentChunker _chunker;
    private readonly IEmbeddingService _embeddingService;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly IUnitOfWork? _unitOfWork;
    private readonly ChunkingOptions _defaultChunkingOptions;
    private readonly IRagDiagnosticsSink? _diagnosticsSink;

    public IngestDocumentUseCase(
        IDocumentRepository documentRepository,
        IVectorStore vectorStore,
        IEnumerable<ITextExtractor> extractors,
        IDocumentChunker chunker,
        IEmbeddingService embeddingService,
        IDateTimeProvider dateTimeProvider,
        IUnitOfWork? unitOfWork = null,
        ChunkingOptions? defaultChunkingOptions = null,
        IRagDiagnosticsSink? diagnosticsSink = null)
    {
        _documentRepository = documentRepository;
        _vectorStore = vectorStore;
        _extractors = extractors;
        _chunker = chunker;
        _embeddingService = embeddingService;
        _dateTimeProvider = dateTimeProvider;
        _unitOfWork = unitOfWork;
        _defaultChunkingOptions = defaultChunkingOptions ?? ChunkingOptions.Default;
        _diagnosticsSink = diagnosticsSink;
    }

    public async Task<IngestDocumentResult> ExecuteAsync(
        IngestDocumentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.FilePath))
            throw new ArgumentException("FilePath is required.", nameof(command));

        cancellationToken.ThrowIfCancellationRequested();

        var totalSw = Stopwatch.StartNew();
        var normalizedPath = command.FilePath.Trim();
        var extractor = _extractors.FirstOrDefault(e => e.CanExtract(normalizedPath))
            ?? throw new NotSupportedException($"No text extractor is registered for file '{Path.GetFileName(normalizedPath)}'.");

        var extractSw = Stopwatch.StartNew();
        var extracted = await extractor.ExtractAsync(normalizedPath, cancellationToken);
        extractSw.Stop();

        var now = _dateTimeProvider.UtcNow;
        var activeEmbedding = _embeddingService.GetActiveModelDescriptor();

        var existing = await _documentRepository.GetBySourcePathAsync(normalizedPath, cancellationToken);
        var isNew = existing is null;

        if (existing is not null &&
            !command.ForceReindex &&
            existing.Status == DocumentStatus.Indexed &&
            string.Equals(existing.ContentHash, extracted.ContentHash, StringComparison.Ordinal) &&
            !existing.HasEmbeddingMismatch(
                activeEmbedding.Provider,
                activeEmbedding.ModelName,
                activeEmbedding.ModelVersion,
                activeEmbedding.Dimensions))
        {
            if (command.AllowedRoles is not null)
            {
                existing.UpdateAccessRoles(command.AllowedRoles);
                await _documentRepository.UpdateAsync(existing, cancellationToken);
            }

            totalSw.Stop();
            var skipDiag = new IngestionDiagnostics(
                existing.Id,
                existing.Chunks.Count,
                extractSw.ElapsedMilliseconds,
                0,
                0,
                0,
                totalSw.ElapsedMilliseconds,
                WasSkippedUnchanged: true,
                ReusedDuplicateContent: false);
            _diagnosticsSink?.RecordIngestion(skipDiag);

            return new IngestDocumentResult(
                existing.Id,
                existing.Title,
                existing.Chunks.Count,
                WasSkippedUnchanged: true,
                ReusedDuplicateContent: false,
                StatusMessage: "Skipped unchanged indexed document.",
                Diagnostics: skipDiag);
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

        // Check for an already-indexed duplicate with identical content hash (reuse chunks + embeddings outside transaction).
        IReadOnlyList<DocumentChunk>? chunks = null;
        IReadOnlyList<float[]>? embeddings = null;
        var reusedDuplicate = false;

        if (!command.ForceReindex && command.ChunkingOptions is null)
        {
            var duplicate = await _documentRepository.GetByContentHashAsync(extracted.ContentHash, cancellationToken);
            if (duplicate is not null &&
                duplicate.Id != document.Id &&
                duplicate.Status == DocumentStatus.Indexed &&
                duplicate.Chunks.Count > 0 &&
                !duplicate.HasEmbeddingMismatch(
                    activeEmbedding.Provider,
                    activeEmbedding.ModelName,
                    activeEmbedding.ModelVersion,
                    activeEmbedding.Dimensions))
            {
                var duplicateVectors = await _vectorStore.GetByDocumentIdAsync(duplicate.Id, cancellationToken);
                if (duplicateVectors.Count == duplicate.Chunks.Count)
                {
                    var vectorByChunkId = duplicateVectors.ToDictionary(v => v.ChunkId, v => v.Embedding);
                    var orderedSourceChunks = duplicate.Chunks.OrderBy(c => c.ChunkIndex).ToArray();
                    if (orderedSourceChunks.All(c => vectorByChunkId.ContainsKey(c.Id)))
                    {
                        chunks = orderedSourceChunks
                            .Select(c => DocumentChunk.Create(
                                document.Id,
                                c.ChunkIndex,
                                c.SectionReference,
                                c.PageNumber,
                                c.Content))
                            .ToArray();

                        embeddings = orderedSourceChunks
                            .Select(c => vectorByChunkId[c.Id])
                            .ToArray();

                        reusedDuplicate = true;
                    }
                }
            }
        }

        // Perform chunking and expensive embedding generation outside the SQLite write transaction.
        long chunkMs = 0;
        long embedMs = 0;
        if (chunks is null || embeddings is null)
        {
            var chunkSw = Stopwatch.StartNew();
            var chunkingOptions = command.ChunkingOptions ?? _defaultChunkingOptions;
            chunks = _chunker.Chunk(document.Id, extracted.Segments, chunkingOptions);
            chunkSw.Stop();
            chunkMs = chunkSw.ElapsedMilliseconds;
            if (chunks.Count == 0)
                throw new InvalidOperationException("Document produced no extractable text chunks.");

            var embedSw = Stopwatch.StartNew();
            embeddings = await _embeddingService.GenerateEmbeddingsAsync(
                chunks.Select(c => c.Content).ToArray(),
                cancellationToken);
            embedSw.Stop();
            embedMs = embedSw.ElapsedMilliseconds;

            if (embeddings.Count != chunks.Count)
                throw new InvalidOperationException("Embedding count did not match chunk count.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        var dimensions = embeddings.Count > 0 ? embeddings[0].Length : (activeEmbedding.Dimensions ?? 0);
        var embeddingMetadata = new EmbeddingMetadata(
            activeEmbedding.Provider,
            activeEmbedding.ModelName,
            activeEmbedding.ModelVersion,
            dimensions,
            activeEmbedding.ConfigKey,
            now);

        var vectorRecords = chunks
            .Select((chunk, index) => new VectorRecord(
                chunk.Id,
                document.Id,
                document.Title,
                chunk.SectionReference,
                chunk.PageNumber,
                chunk.Content,
                embeddings[index],
                activeEmbedding.ConfigKey,
                embeddings[index].Length))
            .ToArray();

        async Task PersistAtomicallyAsync(CancellationToken ct)
        {
            document.ReplaceChunks(chunks, extracted.ContentHash, now, embeddingMetadata);

            if (isNew)
                await _documentRepository.AddAsync(document, ct);
            else
                await _documentRepository.UpdateAsync(document, ct);

            await _vectorStore.ReplaceDocumentVectorsAsync(document.Id, vectorRecords, ct);
        }

        var persistSw = Stopwatch.StartNew();
        if (_unitOfWork is not null)
            await _unitOfWork.ExecuteInTransactionAsync(PersistAtomicallyAsync, cancellationToken);
        else
            await PersistAtomicallyAsync(cancellationToken);
        persistSw.Stop();
        totalSw.Stop();

        var diagnostics = new IngestionDiagnostics(
            document.Id,
            chunks.Count,
            extractSw.ElapsedMilliseconds,
            chunkMs,
            embedMs,
            persistSw.ElapsedMilliseconds,
            totalSw.ElapsedMilliseconds,
            WasSkippedUnchanged: false,
            ReusedDuplicateContent: reusedDuplicate);
        _diagnosticsSink?.RecordIngestion(diagnostics);

        return new IngestDocumentResult(
            document.Id,
            document.Title,
            chunks.Count,
            WasSkippedUnchanged: false,
            ReusedDuplicateContent: reusedDuplicate,
            StatusMessage: reusedDuplicate
                ? "Indexed by reusing embeddings from duplicate content."
                : "Indexed successfully.",
            Diagnostics: diagnostics);
    }
}
