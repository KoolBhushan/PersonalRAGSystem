namespace PersonalRAGSystem.Domain.ValueObjects;

/// <summary>
/// Captures the embedding provider, model, version, and dimensionality used to index a document.
/// </summary>
public sealed record EmbeddingMetadata(
    string Provider,
    string ModelName,
    string? ModelVersion,
    int Dimensions,
    string ConfigKey,
    DateTimeOffset IndexedAtUtc)
{
    public static string BuildConfigKey(string provider, string modelName, string? modelVersion = null)
    {
        var p = string.IsNullOrWhiteSpace(provider) ? "unknown" : provider.Trim().ToLowerInvariant();
        var m = string.IsNullOrWhiteSpace(modelName) ? "default" : modelName.Trim().ToLowerInvariant();
        var v = string.IsNullOrWhiteSpace(modelVersion) ? null : modelVersion.Trim().ToLowerInvariant();
        return v is null ? $"{p}:{m}" : $"{p}:{m}:{v}";
    }
}
