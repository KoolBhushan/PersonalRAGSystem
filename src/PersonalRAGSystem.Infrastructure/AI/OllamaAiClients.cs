using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;

namespace PersonalRAGSystem.Infrastructure.AI;

/// <summary>
/// MEAI embedding generator backed by a local or remote Ollama HTTP endpoint (/api/embed).
/// </summary>
public sealed class OllamaEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    private readonly HttpClient _httpClient;
    private readonly string _model;

    public OllamaEmbeddingGenerator(HttpClient httpClient, string model)
    {
        _httpClient = httpClient;
        _model = model;
        Metadata = new EmbeddingGeneratorMetadata("Ollama", httpClient.BaseAddress, model);
    }

    public EmbeddingGeneratorMetadata Metadata { get; }

    public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var inputList = values.ToArray();
        var response = await _httpClient.PostAsJsonAsync(
            "/api/embed",
            new OllamaEmbedRequest(_model, inputList),
            cancellationToken);

        response.EnsureSuccessStatusCode();

        var payload = await response.Content.ReadFromJsonAsync<OllamaEmbedResponse>(cancellationToken)
            ?? throw new InvalidOperationException("Ollama /api/embed returned an empty response.");

        var embeddings = new GeneratedEmbeddings<Embedding<float>>();
        foreach (var vector in payload.Embeddings)
        {
            embeddings.Add(new Embedding<float>(vector));
        }

        return embeddings;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }

    private sealed record OllamaEmbedRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("input")] string[] Input);

    private sealed record OllamaEmbedResponse(
        [property: JsonPropertyName("embeddings")] float[][] Embeddings);
}

/// <summary>
/// MEAI chat client backed by an Ollama HTTP endpoint (/api/chat).
/// </summary>
public sealed class OllamaChatClient : IChatClient
{
    private readonly HttpClient _httpClient;
    private readonly Func<(string Endpoint, string Model)> _settingsAccessor;

    public OllamaChatClient(HttpClient httpClient, string model)
        : this(httpClient, () => (httpClient.BaseAddress?.ToString().TrimEnd('/') ?? "http://localhost:11434", model))
    {
    }

    public OllamaChatClient(HttpClient httpClient, Func<(string Endpoint, string Model)> settingsAccessor)
    {
        _httpClient = httpClient;
        _settingsAccessor = settingsAccessor;
        var initial = settingsAccessor();
        Metadata = new ChatClientMetadata("Ollama", Uri.TryCreate(initial.Endpoint, UriKind.Absolute, out var u) ? u : httpClient.BaseAddress, initial.Model);
    }

    public ChatClientMetadata Metadata { get; }

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var (endpoint, model) = _settingsAccessor();
        var ollamaMessages = messages
            .Select(m => new OllamaChatMessage(m.Role.Value, m.Text ?? string.Empty))
            .ToArray();

        var chatUri = new Uri($"{endpoint.TrimEnd('/')}/api/chat");
        var response = await _httpClient.PostAsJsonAsync(
            chatUri,
            new OllamaChatRequest(model, ollamaMessages, Stream: false, Think: false),
            cancellationToken);

        response.EnsureSuccessStatusCode();

        var payload = await response.Content.ReadFromJsonAsync<OllamaChatResponse>(cancellationToken)
            ?? throw new InvalidOperationException("Ollama /api/chat returned an empty response.");

        var content = StripThinkBlocks(payload.Message?.Content ?? string.Empty);
        return new ChatResponse(new ChatMessage(ChatRole.Assistant, content))
        {
            ModelId = payload.Model ?? model,
            Usage = new UsageDetails
            {
                InputTokenCount = payload.PromptEvalCount,
                OutputTokenCount = payload.EvalCount
            }
        };
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Streaming is not enabled.");

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }

    private static string StripThinkBlocks(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var start = text.IndexOf("<think>", StringComparison.OrdinalIgnoreCase);
        while (start >= 0)
        {
            var end = text.IndexOf("</think>", start, StringComparison.OrdinalIgnoreCase);
            if (end < 0)
                break;

            text = text.Remove(start, (end + "</think>".Length) - start);
            start = text.IndexOf("<think>", StringComparison.OrdinalIgnoreCase);
        }

        return text.Trim();
    }

    private sealed record OllamaChatMessage(
        [property: JsonPropertyName("role")] string Role,
        [property: JsonPropertyName("content")] string Content);

    private sealed record OllamaChatRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("messages")] OllamaChatMessage[] Messages,
        [property: JsonPropertyName("stream")] bool Stream,
        [property: JsonPropertyName("think")] bool Think);

    private sealed record OllamaChatResponse(
        [property: JsonPropertyName("model")] string? Model,
        [property: JsonPropertyName("message")] OllamaChatMessage? Message,
        [property: JsonPropertyName("prompt_eval_count")] int? PromptEvalCount,
        [property: JsonPropertyName("eval_count")] int? EvalCount);
}
