using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;

namespace PersonalRAGSystem.Infrastructure.AI;

/// <summary>
/// MEAI embedding generator for OpenAI-compatible /v1/embeddings endpoints (OpenAI, Foundry Local, LM Studio).
/// </summary>
public sealed class OpenAICompatibleEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    private readonly HttpClient _httpClient;
    private readonly string _model;

    public OpenAICompatibleEmbeddingGenerator(HttpClient httpClient, string model, string? apiKey)
    {
        _httpClient = httpClient;
        _model = model;
        if (!string.IsNullOrWhiteSpace(apiKey))
            _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        Metadata = new EmbeddingGeneratorMetadata("OpenAICompatible", httpClient.BaseAddress, model);
    }

    public EmbeddingGeneratorMetadata Metadata { get; }

    public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var inputList = values.ToArray();
        var response = await _httpClient.PostAsJsonAsync(
            "/v1/embeddings",
            new OpenAiEmbedRequest(_model, inputList),
            cancellationToken);

        response.EnsureSuccessStatusCode();

        var payload = await response.Content.ReadFromJsonAsync<OpenAiEmbedResponse>(cancellationToken)
            ?? throw new InvalidOperationException("OpenAI-compatible /v1/embeddings returned an empty response.");

        var embeddings = new GeneratedEmbeddings<Embedding<float>>();
        foreach (var item in payload.Data.OrderBy(d => d.Index))
        {
            embeddings.Add(new Embedding<float>(item.Embedding));
        }

        return embeddings;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }

    private sealed record OpenAiEmbedRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("input")] string[] Input);

    private sealed record OpenAiEmbedData(
        [property: JsonPropertyName("index")] int Index,
        [property: JsonPropertyName("embedding")] float[] Embedding);

    private sealed record OpenAiEmbedResponse(
        [property: JsonPropertyName("data")] OpenAiEmbedData[] Data);
}

/// <summary>
/// MEAI chat client for OpenAI-compatible /v1/chat/completions endpoints.
/// </summary>
public sealed class OpenAICompatibleChatClient : IChatClient
{
    private readonly HttpClient _httpClient;
    private readonly string _model;

    public OpenAICompatibleChatClient(HttpClient httpClient, string model, string? apiKey)
    {
        _httpClient = httpClient;
        _model = model;
        if (!string.IsNullOrWhiteSpace(apiKey))
            _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        Metadata = new ChatClientMetadata("OpenAICompatible", httpClient.BaseAddress, model);
    }

    public ChatClientMetadata Metadata { get; }

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var payloadMessages = messages
            .Select(m => new OpenAiChatMessage(m.Role.Value, m.Text ?? string.Empty))
            .ToArray();

        var response = await _httpClient.PostAsJsonAsync(
            "/v1/chat/completions",
            new OpenAiChatRequest(_model, payloadMessages, Temperature: 0.1f),
            cancellationToken);

        response.EnsureSuccessStatusCode();

        var payload = await response.Content.ReadFromJsonAsync<OpenAiChatResponse>(cancellationToken)
            ?? throw new InvalidOperationException("OpenAI-compatible /v1/chat/completions returned an empty response.");

        var answer = payload.Choices.FirstOrDefault()?.Message?.Content ?? string.Empty;
        return new ChatResponse(new ChatMessage(ChatRole.Assistant, answer))
        {
            ModelId = payload.Model ?? _model,
            Usage = new UsageDetails
            {
                InputTokenCount = payload.Usage?.PromptTokens,
                OutputTokenCount = payload.Usage?.CompletionTokens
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

    private sealed record OpenAiChatMessage(
        [property: JsonPropertyName("role")] string Role,
        [property: JsonPropertyName("content")] string Content);

    private sealed record OpenAiChatRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("messages")] OpenAiChatMessage[] Messages,
        [property: JsonPropertyName("temperature")] float Temperature);

    private sealed record OpenAiChoice(
        [property: JsonPropertyName("message")] OpenAiChatMessage? Message);

    private sealed record OpenAiUsage(
        [property: JsonPropertyName("prompt_tokens")] int? PromptTokens,
        [property: JsonPropertyName("completion_tokens")] int? CompletionTokens);

    private sealed record OpenAiChatResponse(
        [property: JsonPropertyName("model")] string? Model,
        [property: JsonPropertyName("choices")] OpenAiChoice[] Choices,
        [property: JsonPropertyName("usage")] OpenAiUsage? Usage);
}
