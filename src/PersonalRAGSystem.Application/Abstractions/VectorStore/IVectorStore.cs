namespace PersonalRAGSystem.Application.Abstractions.VectorStore;

/// <summary>
/// Vector-indexed representation of a document chunk.
/// </summary>
public sealed record VectorRecord(
    Guid ChunkId,
    Guid DocumentId,
    string DocumentTitle,
    string SectionReference,
    int? PageNumber,
    string Content,
    float[] Embedding,
    string? EmbeddingConfigKey = null,
    int EmbeddingDimensions = 0);

/// <summary>
/// Result returned from hybrid/semantic vector retrieval.
/// </summary>
public sealed record VectorSearchResult(
    Guid ChunkId,
    Guid DocumentId,
    string DocumentTitle,
    string SectionReference,
    int? PageNumber,
    string Content,
    double Score);

/// <summary>
/// Provider-neutral vector storage and retrieval port.
/// </summary>
public interface IVectorStore
{
    Task ReplaceDocumentVectorsAsync(
        Guid documentId,
        IReadOnlyList<VectorRecord> records,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<VectorRecord>> GetByDocumentIdAsync(
        Guid documentId,
        CancellationToken cancellationToken);

    Task DeleteByDocumentIdAsync(Guid documentId, CancellationToken cancellationToken);

    /// <summary>
    /// Searches only within the caller's pre-authorized <paramref name="allowedDocumentIds"/>.
    /// </summary>
    Task<IReadOnlyList<VectorSearchResult>> SearchAsync(
        string queryText,
        float[] queryEmbedding,
        IReadOnlyCollection<Guid> allowedDocumentIds,
        int topK,
        double minimumScore,
        CancellationToken cancellationToken) =>
        SearchAsync(queryText, queryEmbedding, allowedDocumentIds, topK, minimumScore, expectedEmbeddingConfigKey: null, cancellationToken);

    /// <summary>
    /// Searches within authorized documents while optionally enforcing a matching embedding configuration key.
    /// </summary>
    Task<IReadOnlyList<VectorSearchResult>> SearchAsync(
        string queryText,
        float[] queryEmbedding,
        IReadOnlyCollection<Guid> allowedDocumentIds,
        int topK,
        double minimumScore,
        string? expectedEmbeddingConfigKey,
        CancellationToken cancellationToken) =>
        SearchAsync(queryText, queryEmbedding, allowedDocumentIds, topK, minimumScore, cancellationToken);
    /// <summary>
    /// Searches within authorized documents using configurable retrieval weights, thresholds, metadata filters, and deduplication.
    /// </summary>
    Task<IReadOnlyList<VectorSearchResult>> SearchAsync(
        string queryText,
        float[] queryEmbedding,
        IReadOnlyCollection<Guid> allowedDocumentIds,
        RetrievalOptions options,
        string? expectedEmbeddingConfigKey,
        RetrievalMetadataFilter? metadataFilter,
        CancellationToken cancellationToken) =>
        SearchAsync(
            queryText,
            queryEmbedding,
            allowedDocumentIds,
            options.TopK,
            options.MinimumRelevanceThreshold,
            expectedEmbeddingConfigKey,
            cancellationToken);
}
