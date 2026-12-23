using PersonalRAGSystem.Application.Abstractions.Persistence;

namespace PersonalRAGSystem.Infrastructure.Persistence;

/// <summary>
/// SQLite EF Core unit-of-work coordinating atomic transactions across Documents, DocumentChunks, and VectorEntries.
/// </summary>
public sealed class SqliteUnitOfWork : IUnitOfWork
{
    private readonly KnowledgeDbContext _dbContext;

    public SqliteUnitOfWork(KnowledgeDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (_dbContext.Database.CurrentTransaction is not null)
        {
            await action(cancellationToken);
            return;
        }

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await action(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            await transaction.CommitAsync(CancellationToken.None);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            _dbContext.ChangeTracker.Clear();
            throw;
        }
    }
}
