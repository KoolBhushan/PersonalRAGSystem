namespace PersonalRAGSystem.Domain.Exceptions;

/// <summary>
/// Represents a domain invariant or business rule violation.
/// </summary>
public sealed class DomainException : Exception
{
    public DomainException(string message) : base(message)
    {
    }

    public DomainException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
