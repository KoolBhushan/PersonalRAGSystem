namespace PersonalRAGSystem.Application.Abstractions.Security;

/// <summary>
/// Persists user-defined role profiles across desktop sessions.
/// </summary>
public interface IRoleCatalogService
{
    Task<IReadOnlyList<string>> LoadRolesAsync(CancellationToken cancellationToken);
    Task SaveRolesAsync(IReadOnlyCollection<string> roles, CancellationToken cancellationToken);
}
