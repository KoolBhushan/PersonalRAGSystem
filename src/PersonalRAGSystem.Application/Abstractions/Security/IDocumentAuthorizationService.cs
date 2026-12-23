using PersonalRAGSystem.Domain.Entities;
using PersonalRAGSystem.Domain.ValueObjects;

namespace PersonalRAGSystem.Application.Abstractions.Security;

public sealed record AuthorizationDecision(
    UserContext User,
    IReadOnlyCollection<Guid> AuthorizedDocumentIds);

/// <summary>
/// Central authorization boundary for document retrieval and conversational follow-ups.
/// Designed so external identity providers (OIDC / Entra ID) can plug in via <see cref="IUserContextProvider"/>.
/// </summary>
public interface IDocumentAuthorizationService
{
    Task<AuthorizationDecision> AuthorizeRetrievalAsync(CancellationToken cancellationToken);

    Task<IReadOnlyCollection<Guid>> FilterAuthorizedDocumentIdsAsync(
        IEnumerable<Guid> candidateDocumentIds,
        CancellationToken cancellationToken);

    bool CanAccess(UserContext user, KnowledgeDocument document);
}
