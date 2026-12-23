using PersonalRAGSystem.Domain.ValueObjects;

namespace PersonalRAGSystem.Infrastructure.Options;

/// <summary>
/// Configuration binding for document chunk size and overlap under the "Chunking" section.
/// </summary>
public sealed class ChunkingSettings
{
    public const string SectionName = "Chunking";

    public int MaxCharacters { get; init; } = 900;
    public int OverlapCharacters { get; init; } = 150;

    public ChunkingOptions ToDomainOptions() => new(MaxCharacters, OverlapCharacters);
}
