namespace PersonalRAGSystem.Application.Abstractions.VectorStore;

public enum RelevanceTier
{
    Insufficient = 0,
    WeaklyRelevant = 1,
    Relevant = 2
}

public sealed record RetrievalMetadataFilter(
    string? DocumentTitleContains = null,
    string? SectionContains = null,
    int? PageNumber = null);

/// <summary>
/// Configurable hybrid retrieval weights, thresholds, context budget, and deduplication settings.
/// </summary>
public sealed class RetrievalOptions
{
    public const string SectionName = "Retrieval";

    public double VectorWeight { get; init; } = 0.45;
    public double KeywordWeight { get; init; } = 0.55;
    public double ExactPhraseBoost { get; init; } = 0.10;
    public double MinimumRelevanceThreshold { get; init; } = 0.15;
    public double StrongRelevanceThreshold { get; init; } = 0.35;
    public int TopK { get; init; } = 5;
    public int MaxContextTokens { get; init; } = 2500;
    public bool DeduplicateNearDuplicates { get; init; } = true;
    public double DuplicateSimilarityThreshold { get; init; } = 0.85;

    public RelevanceTier Classify(double score)
    {
        if (score < MinimumRelevanceThreshold)
            return RelevanceTier.Insufficient;

        return score >= StrongRelevanceThreshold
            ? RelevanceTier.Relevant
            : RelevanceTier.WeaklyRelevant;
    }

    public (double NormalizedVectorWeight, double NormalizedKeywordWeight) GetNormalizedWeights()
    {
        var vw = Math.Max(0.0, VectorWeight);
        var kw = Math.Max(0.0, KeywordWeight);
        var sum = vw + kw;
        if (sum <= double.Epsilon)
            return (0.5, 0.5);

        return (vw / sum, kw / sum);
    }
}
