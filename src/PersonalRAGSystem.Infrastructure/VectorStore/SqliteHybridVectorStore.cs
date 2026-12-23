using PersonalRAGSystem.Application.Abstractions.VectorStore;
using PersonalRAGSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace PersonalRAGSystem.Infrastructure.VectorStore;

/// <summary>
/// SQLite-backed hybrid vector + keyword store with pre-retrieval document-level access filtering,
/// configurable weights/thresholds, metadata filtering, and near-duplicate chunk deduplication.
/// </summary>
public sealed class SqliteHybridVectorStore : IVectorStore
{
    private readonly KnowledgeDbContext _dbContext;

    public SqliteHybridVectorStore(KnowledgeDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task ReplaceDocumentVectorsAsync(
        Guid documentId,
        IReadOnlyList<VectorRecord> records,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(records);

        await DeleteByDocumentIdAsync(documentId, cancellationToken);

        if (records.Count == 0)
            return;

        var entities = records.Select(r => new VectorEntryEntity
        {
            ChunkId = r.ChunkId,
            DocumentId = r.DocumentId,
            DocumentTitle = r.DocumentTitle,
            SectionReference = r.SectionReference,
            PageNumber = r.PageNumber,
            Content = r.Content,
            EmbeddingBlob = SerializeEmbedding(r.Embedding),
            EmbeddingConfigKey = r.EmbeddingConfigKey,
            EmbeddingDimensions = r.EmbeddingDimensions > 0 ? r.EmbeddingDimensions : r.Embedding.Length
        }).ToArray();

        await _dbContext.VectorEntries.AddRangeAsync(entities, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<VectorRecord>> GetByDocumentIdAsync(
        Guid documentId,
        CancellationToken cancellationToken)
    {
        var entries = await _dbContext.VectorEntries
            .AsNoTracking()
            .Where(v => v.DocumentId == documentId)
            .ToListAsync(cancellationToken);

        return entries
            .Select(e => new VectorRecord(
                e.ChunkId,
                e.DocumentId,
                e.DocumentTitle,
                e.SectionReference,
                e.PageNumber,
                e.Content,
                DeserializeEmbedding(e.EmbeddingBlob),
                e.EmbeddingConfigKey,
                e.EmbeddingDimensions))
            .ToArray();
    }

    public async Task DeleteByDocumentIdAsync(Guid documentId, CancellationToken cancellationToken)
    {
        var existing = await _dbContext.VectorEntries
            .Where(v => v.DocumentId == documentId)
            .ToListAsync(cancellationToken);

        if (existing.Count == 0)
            return;

        _dbContext.VectorEntries.RemoveRange(existing);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task<IReadOnlyList<VectorSearchResult>> SearchAsync(
        string queryText,
        float[] queryEmbedding,
        IReadOnlyCollection<Guid> allowedDocumentIds,
        int topK,
        double minimumScore,
        CancellationToken cancellationToken) =>
        SearchAsync(queryText, queryEmbedding, allowedDocumentIds, topK, minimumScore, expectedEmbeddingConfigKey: null, cancellationToken);

    public Task<IReadOnlyList<VectorSearchResult>> SearchAsync(
        string queryText,
        float[] queryEmbedding,
        IReadOnlyCollection<Guid> allowedDocumentIds,
        int topK,
        double minimumScore,
        string? expectedEmbeddingConfigKey,
        CancellationToken cancellationToken) =>
        SearchAsync(
            queryText,
            queryEmbedding,
            allowedDocumentIds,
            new RetrievalOptions
            {
                TopK = topK,
                MinimumRelevanceThreshold = minimumScore
            },
            expectedEmbeddingConfigKey,
            metadataFilter: null,
            cancellationToken);

    public async Task<IReadOnlyList<VectorSearchResult>> SearchAsync(
        string queryText,
        float[] queryEmbedding,
        IReadOnlyCollection<Guid> allowedDocumentIds,
        RetrievalOptions options,
        string? expectedEmbeddingConfigKey,
        RetrievalMetadataFilter? metadataFilter,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(queryEmbedding);
        ArgumentNullException.ThrowIfNull(allowedDocumentIds);
        ArgumentNullException.ThrowIfNull(options);

        var topK = Math.Clamp(options.TopK, 1, 50);
        if (allowedDocumentIds.Count == 0)
            return [];

        var allowedSet = allowedDocumentIds.ToHashSet();
        var normalizedQuery = QueryTextProcessor.NormalizeText(queryText);
        var queryTerms = QueryTextProcessor.Tokenize(queryText);

        var baseQuery = _dbContext.VectorEntries
            .AsNoTracking()
            .Where(v => allowedSet.Contains(v.DocumentId))
            .Where(v => v.EmbeddingDimensions == 0 || v.EmbeddingDimensions == queryEmbedding.Length);

        if (!string.IsNullOrWhiteSpace(expectedEmbeddingConfigKey))
        {
            baseQuery = baseQuery.Where(v =>
                v.EmbeddingConfigKey == null ||
                v.EmbeddingConfigKey == expectedEmbeddingConfigKey);
        }

        if (metadataFilter is not null)
        {
            if (!string.IsNullOrWhiteSpace(metadataFilter.DocumentTitleContains))
            {
                var docPattern = $"%{metadataFilter.DocumentTitleContains.Trim()}%";
                baseQuery = baseQuery.Where(v => EF.Functions.Like(v.DocumentTitle, docPattern));
            }

            if (!string.IsNullOrWhiteSpace(metadataFilter.SectionContains))
            {
                var secPattern = $"%{metadataFilter.SectionContains.Trim()}%";
                baseQuery = baseQuery.Where(v => EF.Functions.Like(v.SectionReference, secPattern));
            }

            if (metadataFilter.PageNumber is > 0)
            {
                baseQuery = baseQuery.Where(v => v.PageNumber == metadataFilter.PageNumber);
            }
        }

        List<VectorEntryEntity> candidates = [];
        var totalCount = await baseQuery.CountAsync(cancellationToken);

        // For large corpora, pre-narrow in SQLite using key query terms to avoid loading 100MB+ of blobs.
        if (totalCount > 1500 && queryTerms.Count > 0)
        {
            var topTerms = queryTerms.OrderByDescending(t => t.Length).Take(4).ToArray();
            var narrowed = new Dictionary<Guid, VectorEntryEntity>();

            foreach (var term in topTerms)
            {
                var pattern = $"%{term}%";
                var matches = await baseQuery
                    .Where(v => EF.Functions.Like(v.Content, pattern))
                    .Take(400)
                    .ToListAsync(cancellationToken);

                foreach (var m in matches)
                    narrowed[m.ChunkId] = m;
            }

            if (narrowed.Count >= topK)
                candidates = [.. narrowed.Values];
        }

        if (candidates.Count == 0)
        {
            candidates = await baseQuery.ToListAsync(cancellationToken);
        }

        if (candidates.Count == 0)
            return [];

        var (vecWeight, keyWeight) = options.GetNormalizedWeights();

        var ranked = candidates
            .Select(entry =>
            {
                var entryVector = DeserializeEmbedding(entry.EmbeddingBlob);
                if (entryVector.Length != queryEmbedding.Length)
                    return null;

                var semanticScore = ComputeCosineSimilarity(queryEmbedding, entryVector);
                var keywordScore = QueryTextProcessor.ComputeKeywordScore(
                    normalizedQuery,
                    queryTerms,
                    entry.Content,
                    options.ExactPhraseBoost);
                var hybridScore = (vecWeight * semanticScore) + (keyWeight * keywordScore);

                return new VectorSearchResult(
                    entry.ChunkId,
                    entry.DocumentId,
                    entry.DocumentTitle,
                    entry.SectionReference,
                    entry.PageNumber,
                    entry.Content,
                    hybridScore);
            })
            .Where(r => r is not null && r.Score >= options.MinimumRelevanceThreshold)
            .Select(r => r!)
            .OrderByDescending(r => r.Score)
            .ThenBy(r => r.PageNumber ?? int.MaxValue)
            .ThenBy(r => r.ChunkId)
            .ToList();

        if (!options.DeduplicateNearDuplicates || ranked.Count <= 1)
            return ranked.Take(topK).ToArray();

        var selected = new List<VectorSearchResult>(topK);
        var selectedTokens = new List<HashSet<string>>(topK);

        foreach (var item in ranked)
        {
            if (selected.Count >= topK)
                break;

            var itemTokens = QueryTextProcessor.Tokenize(item.Content);
            var isDuplicate = selectedTokens.Any(existing =>
                QueryTextProcessor.ComputeJaccardSimilarity(existing, itemTokens) >= options.DuplicateSimilarityThreshold);

            if (!isDuplicate)
            {
                selected.Add(item);
                selectedTokens.Add(itemTokens);
            }
        }

        return selected;
    }

    private static byte[] SerializeEmbedding(float[] embedding)
    {
        var bytes = new byte[embedding.Length * sizeof(float)];
        Buffer.BlockCopy(embedding, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    private static float[] DeserializeEmbedding(byte[] bytes)
    {
        var floats = new float[bytes.Length / sizeof(float)];
        Buffer.BlockCopy(bytes, 0, floats, 0, bytes.Length);
        return floats;
    }

    private static double ComputeCosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length == 0 || a.Length != b.Length)
            return 0.0;

        double dot = 0.0;
        double normA = 0.0;
        double normB = 0.0;

        for (var i = 0; i < a.Length; i++)
        {
            var va = a[i];
            var vb = b[i];
            dot += va * vb;
            normA += va * va;
            normB += vb * vb;
        }

        var denominator = Math.Sqrt(normA) * Math.Sqrt(normB);
        if (denominator <= double.Epsilon)
            return 0.0;

        var cosine = dot / denominator;
        return double.IsNaN(cosine) || double.IsInfinity(cosine)
            ? 0.0
            : Math.Clamp(cosine, 0.0, 1.0);
    }
}
