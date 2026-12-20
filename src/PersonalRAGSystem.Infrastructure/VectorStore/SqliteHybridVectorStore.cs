using PersonalRAGSystem.Application.Abstractions.VectorStore;
using PersonalRAGSystem.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace PersonalRAGSystem.Infrastructure.VectorStore;

/// <summary>
/// SQLite-backed hybrid vector + keyword store with pre-retrieval document-level access filtering.
/// </summary>
public sealed class SqliteHybridVectorStore : IVectorStore
{
    private static readonly char[] TokenSeparators =
        [' ', '\r', '\n', '\t', '.', ',', ';', ':', '!', '?', '(', ')', '[', ']', '{', '}', '"', '\'', '-', '_', '/'];

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a", "an", "and", "are", "as", "at", "be", "by", "can", "could", "did", "do", "does",
        "during", "for", "from", "had", "has", "have", "how", "in", "into", "is", "it", "its",
        "may", "might", "more", "most", "of", "on", "or", "should", "such", "than", "that",
        "the", "their", "them", "then", "there", "these", "they", "this", "those", "to", "was",
        "were", "what", "when", "where", "which", "who", "why", "will", "with", "would",
        "additional", "between", "about", "after", "before", "also", "been", "being"
    };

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
            EmbeddingBlob = SerializeEmbedding(r.Embedding)
        }).ToArray();

        await _dbContext.VectorEntries.AddRangeAsync(entities, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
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

    public async Task<IReadOnlyList<VectorSearchResult>> SearchAsync(
        string queryText,
        float[] queryEmbedding,
        IReadOnlyCollection<Guid> allowedDocumentIds,
        int topK,
        double minimumScore,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(queryEmbedding);
        ArgumentNullException.ThrowIfNull(allowedDocumentIds);

        if (allowedDocumentIds.Count == 0 || topK <= 0)
            return [];

        var allowedSet = allowedDocumentIds.ToHashSet();
        var queryTerms = Tokenize(queryText);

        var baseQuery = _dbContext.VectorEntries
            .AsNoTracking()
            .Where(v => allowedSet.Contains(v.DocumentId));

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

        var scored = candidates
            .Select(entry =>
            {
                var entryVector = DeserializeEmbedding(entry.EmbeddingBlob);
                var semanticScore = ComputeCosineSimilarity(queryEmbedding, entryVector);
                var keywordScore = ComputeKeywordOverlap(queryTerms, entry.Content);
                var hybridScore = (0.45 * semanticScore) + (0.55 * keywordScore);

                return new VectorSearchResult(
                    entry.ChunkId,
                    entry.DocumentId,
                    entry.DocumentTitle,
                    entry.SectionReference,
                    entry.PageNumber,
                    entry.Content,
                    hybridScore);
            })
            .Where(r => r.Score >= minimumScore)
            .OrderByDescending(r => r.Score)
            .Take(topK)
            .ToArray();

        return scored;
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

    private static double ComputeKeywordOverlap(HashSet<string> queryTerms, string content)
    {
        if (queryTerms.Count == 0 || string.IsNullOrWhiteSpace(content))
            return 0.0;

        var contentTerms = Tokenize(content);
        if (contentTerms.Count == 0)
            return 0.0;

        var matches = queryTerms.Count(contentTerms.Contains);
        return (double)matches / queryTerms.Count;
    }

    private static HashSet<string> Tokenize(string text)
    {
        return text
            .Split(TokenSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => t.ToLowerInvariant())
            .Where(t => t.Length >= 2 && !StopWords.Contains(t))
            .ToHashSet(StringComparer.Ordinal);
    }
}
