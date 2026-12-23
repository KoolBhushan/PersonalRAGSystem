namespace PersonalRAGSystem.Application.Abstractions.AI;

/// <summary>
/// Grounded context chunk supplied to the chat completion model.
/// </summary>
public sealed record GroundedContextItem(
    Guid DocumentId,
    string DocumentTitle,
    string SectionReference,
    int? PageNumber,
    string Content,
    double RelevanceScore,
    Guid ChunkId = default);

/// <summary>
/// Request for generating a grounded answer from retrieved context.
/// </summary>
public sealed record GroundedAnswerRequest(
    string Question,
    IReadOnlyList<GroundedContextItem> ContextItems);

/// <summary>
/// Result returned by the chat completion service.
/// </summary>
public sealed record GroundedAnswerResult(
    string Answer,
    string ModelId,
    int? PromptTokens,
    int? CompletionTokens,
    long? LatencyMs = null);

/// <summary>
/// Provider-neutral grounded chat completion port.
/// </summary>
public interface IChatCompletionService
{
    Task<GroundedAnswerResult> GenerateGroundedAnswerAsync(
        GroundedAnswerRequest request,
        CancellationToken cancellationToken);

    Task<GroundedAnswerResult> GenerateGroundedAnswerStreamingAsync(
        GroundedAnswerRequest request,
        Func<string, Task> onTextDelta,
        CancellationToken cancellationToken);
}
