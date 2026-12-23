using Microsoft.Extensions.Logging;
using PersonalRAGSystem.Application.Abstractions.Diagnostics;

namespace PersonalRAGSystem.Infrastructure.Diagnostics;

/// <summary>
/// Logs structured RAG pipeline timings, counts, and scores without emitting sensitive document text.
/// </summary>
public sealed class StructuredRagDiagnosticsSink : IRagDiagnosticsSink
{
    private readonly ILogger<StructuredRagDiagnosticsSink> _logger;

    public StructuredRagDiagnosticsSink(ILogger<StructuredRagDiagnosticsSink> logger)
    {
        _logger = logger;
    }

    public void RecordIngestion(IngestionDiagnostics diagnostics)
    {
        try
        {
            _logger.LogInformation(
                "RAG Ingestion completed: DocumentId={DocumentId}, Chunks={ChunkCount}, ExtractMs={ExtractionMs}, ChunkMs={ChunkingMs}, EmbedMs={EmbeddingMs}, PersistMs={PersistenceMs}, TotalMs={TotalMs}, Skipped={Skipped}, ReusedDuplicate={ReusedDuplicate}",
                diagnostics.DocumentId,
                diagnostics.ChunkCount,
                diagnostics.ExtractionDurationMs,
                diagnostics.ChunkingDurationMs,
                diagnostics.EmbeddingDurationMs,
                diagnostics.PersistenceDurationMs,
                diagnostics.TotalDurationMs,
                diagnostics.WasSkippedUnchanged,
                diagnostics.ReusedDuplicateContent);
        }
        catch
        {
            // Diagnostics must never fail the ingestion pipeline.
        }
    }

    public void RecordQuery(QueryDiagnostics diagnostics)
    {
        try
        {
            var topScore = diagnostics.RetrievalScores.Count > 0 ? diagnostics.RetrievalScores[0] : 0.0;
            _logger.LogInformation(
                "RAG Query completed: ConversationId={ConversationId}, Rewritten={WasRewritten}, RewriteMs={RewriteMs}, RetrievalMs={RetrievalMs}, RetrievedChunks={ChunkCount}, TopScore={TopScore:F3}, LlmMs={LlmMs}, TotalMs={TotalMs}, GroundingStatus={GroundingStatus}, SupportRatio={SupportRatio:F3}",
                diagnostics.ConversationId,
                diagnostics.WasQueryRewritten,
                diagnostics.QueryRewriteDurationMs,
                diagnostics.RetrievalDurationMs,
                diagnostics.RetrievedChunkCount,
                topScore,
                diagnostics.LlmDurationMs,
                diagnostics.TotalDurationMs,
                diagnostics.GroundingStatus,
                diagnostics.GroundingSupportRatio);
        }
        catch
        {
            // Diagnostics must never fail the query pipeline.
        }
    }
}
