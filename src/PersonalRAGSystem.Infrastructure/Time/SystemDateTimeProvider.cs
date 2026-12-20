using PersonalRAGSystem.Application.Abstractions.Time;

namespace PersonalRAGSystem.Infrastructure.Time;

public sealed class SystemDateTimeProvider : IDateTimeProvider
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
