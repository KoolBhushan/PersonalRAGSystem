namespace PersonalRAGSystem.Infrastructure.Options;

public sealed class AiOptions
{
    public const string SectionName = "Ai";

    /// <summary>
    /// Supported values: "LocalDeterministic", "Ollama", "OpenAICompatible".
    /// </summary>
    public string Provider { get; init; } = "LocalDeterministic";

    /// <summary>
    /// Optional override for embeddings ("LocalDeterministic", "Ollama", "OpenAICompatible").
    /// Defaults to <see cref="Provider"/> when omitted.
    /// </summary>
    public string? EmbeddingProvider { get; init; }

    public string Endpoint { get; init; } = "http://localhost:11434";
    public string ChatModel { get; init; } = "llama3.2";
    public string EmbeddingModel { get; init; } = "nomic-embed-text";
    public string? ApiKey { get; init; }
    public int RequestTimeoutSeconds { get; init; } = 60;
}
