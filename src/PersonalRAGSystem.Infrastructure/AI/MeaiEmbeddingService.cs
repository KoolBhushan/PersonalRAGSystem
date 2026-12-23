using PersonalRAGSystem.Application.Abstractions.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace PersonalRAGSystem.Infrastructure.AI;

/// <summary>
/// Application port adapter wrapping <see cref="IEmbeddingGenerator{TInput, TEmbedding}"/>.
/// </summary>
public sealed class MeaiEmbeddingService : IEmbeddingService
{
    private readonly IEmbeddingGenerator<string, Embedding<float>> _generator;
    private readonly ILogger<MeaiEmbeddingService> _logger;

    public MeaiEmbeddingService(
        IEmbeddingGenerator<string, Embedding<float>> generator,
        ILogger<MeaiEmbeddingService> logger)
    {
        _generator = generator;
        _logger = logger;
    }

    public EmbeddingModelDescriptor GetActiveModelDescriptor()
    {
        var metadata = _generator.GetService<EmbeddingGeneratorMetadata>();
        var provider = string.IsNullOrWhiteSpace(metadata?.ProviderName) ? "LocalDeterministic" : metadata.ProviderName;
        var model = string.IsNullOrWhiteSpace(metadata?.DefaultModelId) ? "deterministic-hash-v1" : metadata.DefaultModelId;
        var dimensions = metadata?.DefaultModelDimensions;
        return new EmbeddingModelDescriptor(provider, model, ModelVersion: null, Dimensions: dimensions);
    }

    public async Task<float[]> GenerateEmbeddingAsync(string text, CancellationToken cancellationToken)
    {
        var result = await GenerateEmbeddingsAsync([text], cancellationToken);
        return result[0];
    }

    public async Task<IReadOnlyList<float[]>> GenerateEmbeddingsAsync(
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(texts);
        if (texts.Count == 0)
            return [];

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var generated = await _generator.GenerateAsync(texts, cancellationToken: cancellationToken);
        sw.Stop();

        var metadata = _generator.GetService<EmbeddingGeneratorMetadata>();
        _logger.LogInformation(
            "Generated {Count} embeddings using provider {Provider} ({Model}) in {ElapsedMs} ms.",
            texts.Count,
            metadata?.ProviderName ?? "unknown",
            metadata?.DefaultModelId ?? "unknown",
            sw.ElapsedMilliseconds);

        return generated.Select(e => e.Vector.ToArray()).ToArray();
    }
}
