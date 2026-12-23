using PersonalRAGSystem.Domain.Entities;

namespace PersonalRAGSystem.Application.Abstractions.AI;

public sealed record QueryRewriteResult(
    string OriginalQuestion,
    string StandaloneQuery,
    bool WasRewritten,
    long DurationMs);

/// <summary>
/// Rewrites follow-up/clarification questions into standalone retrieval queries using relevant prior turns,
/// while leaving independent or topic-shifted questions untouched.
/// </summary>
public interface IQueryRewriter
{
    Task<QueryRewriteResult> RewriteAsync(
        string question,
        IReadOnlyList<ConversationMessage> recentHistory,
        CancellationToken cancellationToken);
}
