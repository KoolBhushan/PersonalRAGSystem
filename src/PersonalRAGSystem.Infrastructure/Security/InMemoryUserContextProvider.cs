using PersonalRAGSystem.Application.Abstractions.Security;
using PersonalRAGSystem.Domain.ValueObjects;

namespace PersonalRAGSystem.Infrastructure.Security;

/// <summary>
/// Thread-safe user context provider for desktop sessions, enabling role-based access verification.
/// </summary>
public sealed class InMemoryUserContextProvider : IUserContextProvider
{
    private readonly Lock _lock = new();
    private UserContext _currentUser = new("employee-1", "Standard Employee", ["Employee"]);

    public UserContext GetCurrentUser()
    {
        lock (_lock)
        {
            return _currentUser;
        }
    }

    public void SetCurrentUser(UserContext userContext)
    {
        ArgumentNullException.ThrowIfNull(userContext);

        lock (_lock)
        {
            _currentUser = userContext;
        }
    }
}
