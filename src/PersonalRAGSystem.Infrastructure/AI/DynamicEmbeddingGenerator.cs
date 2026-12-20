using Microsoft.Extensions.AI;

namespace PersonalRAGSystem.Infrastructure.AI;

/// <summary>
/// Routes embedding generation to either LocalDeterministic or Ollama dynamically based on runtime settings.
/// </summary>
internal sealed class DynamicEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    private readonly RuntimeAiHealthAndSettingsService _runtimeSettings;
    private readonly DeterministicEmbeddingGenerator _deterministic;
    private readonly OllamaEmbeddingGenerator _ollama;

    public DynamicEmbeddingGenerator(
        RuntimeAiHealthAndSettingsService runtimeSettings,
        DeterministicEmbeddingGenerator deterministic,
        OllamaEmbeddingGenerator ollama)
    {
        _runtimeSettings = runtimeSettings;
        _deterministic = deterministic;
        _ollama = ollama;
    }

    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var current = _runtimeSettings.GetSettings();
        IEmbeddingGenerator<string, Embedding<float>> target =
            string.Equals(current.EmbeddingProvider, "Ollama", StringComparison.OrdinalIgnoreCase)
                ? _ollama
                : _deterministic;

        return target.GenerateAsync(values, options, cancellationToken);
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        var current = _runtimeSettings.GetSettings();
        IEmbeddingGenerator<string, Embedding<float>> target =
            string.Equals(current.EmbeddingProvider, "Ollama", StringComparison.OrdinalIgnoreCase)
                ? _ollama
                : _deterministic;

        return target.GetService(serviceType, serviceKey);
    }

    public void Dispose()
    {
        _deterministic.Dispose();
        _ollama.Dispose();
    }
}
