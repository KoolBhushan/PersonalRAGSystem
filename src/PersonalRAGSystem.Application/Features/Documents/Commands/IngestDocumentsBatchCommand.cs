using PersonalRAGSystem.Domain.ValueObjects;

namespace PersonalRAGSystem.Application.Features.Documents.Commands;

public sealed record IngestDocumentsBatchCommand(
    IReadOnlyList<string> FilePaths,
    IReadOnlyCollection<string>? AllowedRoles = null,
    bool ForceReindex = false,
    ChunkingOptions? ChunkingOptions = null);

public sealed record IngestDocumentFailure(
    string FileName,
    string Reason);

public sealed record IngestDocumentsBatchResult(
    int TotalFiles,
    int IndexedCount,
    int SkippedUnchangedCount,
    int TotalChunksIndexed,
    IReadOnlyList<IngestDocumentFailure> Failures);
