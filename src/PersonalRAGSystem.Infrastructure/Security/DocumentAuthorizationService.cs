using Microsoft.Extensions.Logging;
using PersonalRAGSystem.Application.Abstractions.Persistence;
using PersonalRAGSystem.Application.Abstractions.Security;
using PersonalRAGSystem.Domain.Entities;
using PersonalRAGSystem.Domain.ValueObjects;

namespace PersonalRAGSystem.Infrastructure.Security;

/// <summary>
/// Enforces document-level RBAC before any vector search, ranking, or LLM prompt construction.
/// </summary>
public sealed class DocumentAuthorizationService : IDocumentAuthorizationService
{
    private readonly IUserContextProvider _userContextProvider;
    private readonly IDocumentRepository _documentRepository;
    private readonly ILogger<DocumentAuthorizationService> _logger;

    public DocumentAuthorizationService(
        IUserContextProvider userContextProvider,
        IDocumentRepository documentRepository,
        ILogger<DocumentAuthorizationService> logger)
    {
        _userContextProvider = userContextProvider;
        _documentRepository = documentRepository;
        _logger = logger;
    }

    public async Task<AuthorizationDecision> AuthorizeRetrievalAsync(CancellationToken cancellationToken)
    {
        var currentUser = _userContextProvider.GetCurrentUser();
        if (currentUser is null || string.IsNullOrWhiteSpace(currentUser.UserId))
            throw new UnauthorizedAccessException("A valid authenticated user context is required.");

        var authorizedIds = await _documentRepository.GetAuthorizedDocumentIdsAsync(currentUser, cancellationToken);
        if (authorizedIds.Count == 0)
        {
            _logger.LogInformation(
                "Authorization check for user {UserId} with roles [{Roles}] yielded 0 authorized indexed documents.",
                currentUser.UserId,
                string.Join(", ", currentUser.Roles));
        }

        return new AuthorizationDecision(currentUser, authorizedIds);
    }

    public async Task<IReadOnlyCollection<Guid>> FilterAuthorizedDocumentIdsAsync(
        IEnumerable<Guid> candidateDocumentIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(candidateDocumentIds);

        var decision = await AuthorizeRetrievalAsync(cancellationToken);
        if (decision.AuthorizedDocumentIds.Count == 0)
            return [];

        var authorizedSet = decision.AuthorizedDocumentIds.ToHashSet();
        return candidateDocumentIds
            .Where(id => id != Guid.Empty && authorizedSet.Contains(id))
            .Distinct()
            .ToArray();
    }

    public bool CanAccess(UserContext user, KnowledgeDocument document)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(document);
        return document.CanBeAccessedBy(user);
    }
}
