namespace PersonalRAGSystem.Infrastructure.Persistence;

/// <summary>
/// Persistence entity for storing chunk embeddings in SQLite.
/// </summary>
public sealed class VectorEntryEntity
{
    public Guid ChunkId { get; set; }
    public Guid DocumentId { get; set; }
    public string DocumentTitle { get; set; } = string.Empty;
    public string SectionReference { get; set; } = string.Empty;
    public int? PageNumber { get; set; }
    public string Content { get; set; } = string.Empty;
    public byte[] EmbeddingBlob { get; set; } = [];
    public string? EmbeddingConfigKey { get; set; }
    public int EmbeddingDimensions { get; set; }
}
