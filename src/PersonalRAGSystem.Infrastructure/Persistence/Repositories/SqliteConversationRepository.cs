using Microsoft.EntityFrameworkCore;
using PersonalRAGSystem.Application.Abstractions.Persistence;
using PersonalRAGSystem.Domain.Entities;

namespace PersonalRAGSystem.Infrastructure.Persistence.Repositories;

public sealed class SqliteConversationRepository : IConversationRepository
{
    private readonly KnowledgeDbContext _dbContext;

    public SqliteConversationRepository(KnowledgeDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<Conversation?> GetByIdAsync(Guid id, string userId, CancellationToken cancellationToken) =>
        _dbContext.Conversations
            .Include(c => c.Messages)
            .FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId, cancellationToken);

    public async Task<IReadOnlyList<Conversation>> ListByUserAsync(string userId, CancellationToken cancellationToken)
    {
        var list = await _dbContext.Conversations
            .AsNoTracking()
            .Where(c => c.UserId == userId)
            .ToListAsync(cancellationToken);

        return list.OrderByDescending(c => c.UpdatedAtUtc).ToArray();
    }

    public async Task AddAsync(Conversation conversation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(conversation);
        await _dbContext.Conversations.AddAsync(conversation, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(Conversation conversation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(conversation);

        var existingIds = await _dbContext.ConversationMessages
            .Where(m => m.ConversationId == conversation.Id)
            .Select(m => m.Id)
            .ToHashSetAsync(cancellationToken);

        var newMessages = conversation.Messages
            .Where(m => !existingIds.Contains(m.Id))
            .ToArray();

        if (newMessages.Length > 0)
            await _dbContext.ConversationMessages.AddRangeAsync(newMessages, cancellationToken);

        _dbContext.Conversations.Update(conversation);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(Guid id, string userId, CancellationToken cancellationToken)
    {
        var conversation = await _dbContext.Conversations
            .FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId, cancellationToken);

        if (conversation is null)
            return;

        _dbContext.Conversations.Remove(conversation);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }
}
