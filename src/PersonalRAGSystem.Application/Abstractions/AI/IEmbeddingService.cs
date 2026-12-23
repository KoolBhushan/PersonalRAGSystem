using PersonalRAGSystem.Domain.ValueObjects;

namespace PersonalRAGSystem.Application.Abstractions.AI;

/// <summary>
/// Describes the active embedding model configuration independently of the chat LLM.
/// </summary>
public sealed record EmbeddingModelDescriptor(
    string Provider,
    string ModelName,
    string? ModelVersion = null,
    int? Dimensions = null)
{
    public string ConfigKey => EmbeddingMetadata.BuildConfigKey(Provider, ModelName, ModelVersion);
}

/// <summary>
/// Provider-neutral embedding generation port.
/// </summary>
public interface IEmbeddingService
{
    EmbeddingModelDescriptor GetActiveModelDescriptor() =>
        new("LocalDeterministic", "deterministic-hash-v1", "1", Dimensions: null);

    Task<float[]> GenerateEmbeddingAsync(string text, CancellationToken cancellationToken);
    Task<IReadOnlyList<float[]>> GenerateEmbeddingsAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken);
}
