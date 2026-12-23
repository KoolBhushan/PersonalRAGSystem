using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;

namespace PersonalRAGSystem.Infrastructure.AI;

/// <summary>
/// MEAI embedding generator backed by a local or remote Ollama HTTP endpoint (/api/embed).
/// </summary>
public sealed class OllamaEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    private readonly HttpClient _httpClient;
    private readonly Func<(string Endpoint, string Model)> _settingsAccessor;

    public OllamaEmbeddingGenerator(HttpClient httpClient, string model)
        : this(httpClient, () => (httpClient.BaseAddress?.ToString().TrimEnd('/') ?? "http://localhost:11434", model))
    {
    }

    public OllamaEmbeddingGenerator(HttpClient httpClient, Func<(string Endpoint, string Model)> settingsAccessor)
    {
        _httpClient = httpClient;
        _settingsAccessor = settingsAccessor;
        var initial = settingsAccessor();
        Metadata = new EmbeddingGeneratorMetadata(
            "Ollama",
            Uri.TryCreate(initial.Endpoint, UriKind.Absolute, out var u) ? u : httpClient.BaseAddress,
            initial.Model);
    }

    public EmbeddingGeneratorMetadata Metadata { get; }

    public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var (endpoint, model) = _settingsAccessor();
        var inputList = values.ToArray();
        var embedUri = new Uri($"{endpoint.TrimEnd('/')}/api/embed");

        var response = await _httpClient.PostAsJsonAsync(
            embedUri,
            new OllamaEmbedRequest(model, inputList),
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

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        if (serviceKey is not null)
            return null;

        if (serviceType == typeof(EmbeddingGeneratorMetadata))
        {
            var (endpoint, model) = _settingsAccessor();
            return new EmbeddingGeneratorMetadata(
                "Ollama",
                Uri.TryCreate(endpoint, UriKind.Absolute, out var u) ? u : _httpClient.BaseAddress,
                model);
        }

        return serviceType.IsInstanceOfType(this) ? this : null;
    }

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
/// MEAI chat client backed by an Ollama HTTP endpoint (/api/chat) with streaming and bounded token generation.
/// </summary>
public sealed class OllamaChatClient : IChatClient
{
    private const int DefaultMaxOutputTokens = 320;
    private const float DefaultTemperature = 0.1f;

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
        Metadata = new ChatClientMetadata(
            "Ollama",
            Uri.TryCreate(initial.Endpoint, UriKind.Absolute, out var u) ? u : httpClient.BaseAddress,
            initial.Model);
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
        var request = new OllamaChatRequest(
            model,
            ollamaMessages,
            Stream: false,
            Think: false,
            Options: new OllamaRequestOptions(DefaultMaxOutputTokens, DefaultTemperature));

        var response = await _httpClient.PostAsJsonAsync(chatUri, request, cancellationToken);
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

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var (endpoint, model) = _settingsAccessor();
        var ollamaMessages = messages
            .Select(m => new OllamaChatMessage(m.Role.Value, m.Text ?? string.Empty))
            .ToArray();

        var chatUri = new Uri($"{endpoint.TrimEnd('/')}/api/chat");
        var payloadObj = new OllamaChatRequest(
            model,
            ollamaMessages,
            Stream: true,
            Think: false,
            Options: new OllamaRequestOptions(DefaultMaxOutputTokens, DefaultTemperature));

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, chatUri)
        {
            Content = new StringContent(JsonSerializer.Serialize(payloadObj), Encoding.UTF8, "application/json")
        };

        using var response = await _httpClient.SendAsync(
            httpRequest,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);

        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line))
                continue;

            var chunk = JsonSerializer.Deserialize<OllamaChatResponse>(line);
            if (chunk is null)
                continue;

            var delta = chunk.Message?.Content;
            if (!string.IsNullOrEmpty(delta))
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, delta)
                {
                    ModelId = chunk.Model ?? model
                };
            }

            if (chunk.Done)
            {
                var finalUpdate = new ChatResponseUpdate(ChatRole.Assistant, string.Empty)
                {
                    ModelId = chunk.Model ?? model
                };

                if (chunk.PromptEvalCount.HasValue || chunk.EvalCount.HasValue)
                {
                    finalUpdate.Contents.Add(new UsageContent(new UsageDetails
                    {
                        InputTokenCount = chunk.PromptEvalCount,
                        OutputTokenCount = chunk.EvalCount
                    }));
                }

                yield return finalUpdate;
                break;
            }
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        if (serviceKey is not null)
            return null;

        if (serviceType == typeof(EmbeddingGeneratorMetadata))
        {
            var (endpoint, model) = _settingsAccessor();
            return new EmbeddingGeneratorMetadata(
                "Ollama",
                Uri.TryCreate(endpoint, UriKind.Absolute, out var u) ? u : _httpClient.BaseAddress,
                model);
        }

        return serviceType.IsInstanceOfType(this) ? this : null;
    }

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

    private sealed record OllamaRequestOptions(
        [property: JsonPropertyName("num_predict")] int NumPredict,
        [property: JsonPropertyName("temperature")] float Temperature);

    private sealed record OllamaChatRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("messages")] OllamaChatMessage[] Messages,
        [property: JsonPropertyName("stream")] bool Stream,
        [property: JsonPropertyName("think")] bool Think,
        [property: JsonPropertyName("options")] OllamaRequestOptions Options);

    private sealed record OllamaChatResponse(
        [property: JsonPropertyName("model")] string? Model,
        [property: JsonPropertyName("message")] OllamaChatMessage? Message,
        [property: JsonPropertyName("done")] bool Done,
        [property: JsonPropertyName("prompt_eval_count")] int? PromptEvalCount,
        [property: JsonPropertyName("eval_count")] int? EvalCount);
}
