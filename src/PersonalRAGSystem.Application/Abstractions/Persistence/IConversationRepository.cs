using PersonalRAGSystem.Domain.Entities;

namespace PersonalRAGSystem.Application.Abstractions.Persistence;

public interface IConversationRepository
{
    Task<Conversation?> GetByIdAsync(Guid id, string userId, CancellationToken cancellationToken);
    Task<IReadOnlyList<Conversation>> ListByUserAsync(string userId, CancellationToken cancellationToken);
    Task AddAsync(Conversation conversation, CancellationToken cancellationToken);
    Task UpdateAsync(Conversation conversation, CancellationToken cancellationToken);
    Task DeleteAsync(Guid id, string userId, CancellationToken cancellationToken);
}
