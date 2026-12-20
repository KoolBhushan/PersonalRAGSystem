using PersonalRAGSystem.Domain.Exceptions;

namespace PersonalRAGSystem.Domain.ValueObjects;

/// <summary>
/// Represents the authenticated user context used for document-level access control.
/// </summary>
public sealed record UserContext
{
    public string UserId { get; }
    public string DisplayName { get; }
    public IReadOnlyCollection<string> Roles { get; }

    public UserContext(string userId, string displayName, IEnumerable<string>? roles = null)
    {
        if (string.IsNullOrWhiteSpace(userId))
            throw new DomainException("UserId is required.");

        if (string.IsNullOrWhiteSpace(displayName))
            throw new DomainException("DisplayName is required.");

        UserId = userId.Trim();
        DisplayName = displayName.Trim();
        Roles = (roles ?? [])
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => r.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>
    /// Determines whether this user is authorized to access a resource with the given allowed roles.
    /// An empty allowed-roles list indicates the document is accessible to all authenticated users.
    /// </summary>
    public bool HasAccessTo(IEnumerable<string> allowedRoles)
    {
        ArgumentNullException.ThrowIfNull(allowedRoles);

        var roleList = allowedRoles as ICollection<string> ?? allowedRoles.ToList();
        if (roleList.Count == 0)
            return true;

        return Roles.Any(userRole =>
            roleList.Any(allowed => string.Equals(userRole, allowed, StringComparison.OrdinalIgnoreCase)));
    }
}
