using PersonalRAGSystem.Domain.Entities;
using PersonalRAGSystem.Domain.ValueObjects;

namespace PersonalRAGSystem.Application.Abstractions.Persistence;

/// <summary>
/// Persistence boundary for managing controlled knowledge documents and their metadata.
/// </summary>
public interface IDocumentRepository
{
    Task<KnowledgeDocument?> GetByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<KnowledgeDocument?> GetBySourcePathAsync(string sourcePath, CancellationToken cancellationToken);
    Task<KnowledgeDocument?> GetByContentHashAsync(string contentHash, CancellationToken cancellationToken);
    Task<IReadOnlyList<KnowledgeDocument>> ListAllAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<Guid>> GetAuthorizedDocumentIdsAsync(UserContext user, CancellationToken cancellationToken);
    Task AddAsync(KnowledgeDocument document, CancellationToken cancellationToken);
    Task UpdateAsync(KnowledgeDocument document, CancellationToken cancellationToken);
    Task DeleteAsync(Guid id, CancellationToken cancellationToken);
}
