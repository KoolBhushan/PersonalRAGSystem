namespace PersonalRAGSystem.Application.Abstractions.AI;

public enum GroundingStatus
{
    InsufficientEvidence = 0,
    Grounded = 1,
    PartiallySupported = 2,
    ConflictingEvidence = 3,
    Unsupported = 4
}

public sealed record GroundingValidationResult(
    GroundingStatus Status,
    bool IsSupported,
    double SupportRatio,
    bool HasConflictingEvidence,
    string? ConflictSummary,
    IReadOnlyList<Guid> SupportingChunkIds,
    string ValidatedAnswer);

/// <summary>
/// Validates generated RAG answers against retrieved context chunks for claim support,
/// citation accuracy, fabricated numbers/claims, and conflicting evidence.
/// </summary>
public interface IGroundingValidator
{
    GroundingValidationResult Validate(
        string question,
        string answer,
        IReadOnlyList<GroundedContextItem> retrievedContext);
}
