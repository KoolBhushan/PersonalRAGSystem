namespace PersonalRAGSystem.Application.Abstractions.Time;

/// <summary>
/// Abstraction over system clock for deterministic testing.
/// </summary>
public interface IDateTimeProvider
{
    DateTimeOffset UtcNow { get; }
}
