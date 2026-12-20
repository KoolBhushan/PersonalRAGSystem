using PersonalRAGSystem.Domain.Exceptions;

namespace PersonalRAGSystem.Domain.ValueObjects;

/// <summary>
/// Configuration parameters controlling how documents are split into chunks.
/// </summary>
public sealed record ChunkingOptions
{
    public int MaxCharacters { get; }
    public int OverlapCharacters { get; }

    public ChunkingOptions(int maxCharacters = 900, int overlapCharacters = 150)
    {
        if (maxCharacters < 100)
            throw new DomainException("MaxCharacters must be at least 100.");

        if (overlapCharacters < 0)
            throw new DomainException("OverlapCharacters cannot be negative.");

        if (overlapCharacters >= maxCharacters)
            throw new DomainException("OverlapCharacters must be smaller than MaxCharacters.");

        MaxCharacters = maxCharacters;
        OverlapCharacters = overlapCharacters;
    }

    public static ChunkingOptions Default => new();
}
