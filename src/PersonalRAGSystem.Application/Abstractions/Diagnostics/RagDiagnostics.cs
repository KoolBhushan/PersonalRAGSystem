using PersonalRAGSystem.Application.Abstractions.AI;

namespace PersonalRAGSystem.Application.Abstractions.Diagnostics;

public sealed record IngestionDiagnostics(
    Guid DocumentId,
    int ChunkCount,
    long ExtractionDurationMs,
    long ChunkingDurationMs,
    long EmbeddingDurationMs,
    long PersistenceDurationMs,
    long TotalDurationMs,
    bool WasSkippedUnchanged,
    bool ReusedDuplicateContent);

public sealed record QueryDiagnostics(
    Guid? ConversationId,
    bool WasQueryRewritten,
    long QueryRewriteDurationMs,
    long RetrievalDurationMs,
    int RetrievedChunkCount,
    IReadOnlyList<double> RetrievalScores,
    long LlmDurationMs,
    long TotalDurationMs,
    GroundingStatus GroundingStatus,
    double GroundingSupportRatio);

/// <summary>
/// Structured telemetry sink for the RAG pipeline. Implementations must avoid logging sensitive document content by default.
/// </summary>
public interface IRagDiagnosticsSink
{
    void RecordIngestion(IngestionDiagnostics diagnostics);
    void RecordQuery(QueryDiagnostics diagnostics);
}
