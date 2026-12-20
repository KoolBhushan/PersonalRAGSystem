using PersonalRAGSystem.Domain.ValueObjects;

namespace PersonalRAGSystem.Application.Abstractions.Security;

/// <summary>
/// Provides the current user context for access-control enforcement.
/// </summary>
public interface IUserContextProvider
{
    UserContext GetCurrentUser();
    void SetCurrentUser(UserContext userContext);
}
