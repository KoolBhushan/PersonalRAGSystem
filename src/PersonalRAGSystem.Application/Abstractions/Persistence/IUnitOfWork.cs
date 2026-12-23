namespace PersonalRAGSystem.Application.Abstractions.Persistence;

/// <summary>
/// Coordinates atomic persistence across repositories and vector stores.
/// </summary>
public interface IUnitOfWork
{
    /// <summary>
    /// Executes <paramref name="action"/> inside an atomic transaction, rolling back on failure or cancellation.
    /// </summary>
    Task ExecuteInTransactionAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken);
}
