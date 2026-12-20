using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using PersonalRAGSystem.Application.Abstractions.AI;
using PersonalRAGSystem.Infrastructure.Options;

namespace PersonalRAGSystem.Infrastructure.AI;

/// <summary>
/// Thread-safe runtime AI settings store and Ollama health-check service.
/// Persists user overrides in LocalApplicationData so Ollama URL/model/embedding changes survive restarts.
/// </summary>
public sealed class RuntimeAiHealthAndSettingsService : IAiHealthAndSettingsService
{
    private readonly Lock _lock = new();
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly string _settingsFilePath;

    private string _provider;
    private string _endpoint;
    private string _chatModel;
    private string _embeddingProvider;
    private string _embeddingModel;

    public RuntimeAiHealthAndSettingsService(
        IOptions<AiOptions> aiOptions,
        IHttpClientFactory httpClientFactory,
        string? settingsFilePath = null)
    {
        ArgumentNullException.ThrowIfNull(aiOptions);
        _httpClientFactory = httpClientFactory;

        var initial = aiOptions.Value;
        _provider = initial.Provider;
        _endpoint = initial.Endpoint.TrimEnd('/');
        _chatModel = initial.ChatModel;
        _embeddingProvider = string.IsNullOrWhiteSpace(initial.EmbeddingProvider)
            ? initial.Provider
            : initial.EmbeddingProvider;
        _embeddingModel = initial.EmbeddingModel;

        if (!string.IsNullOrWhiteSpace(settingsFilePath))
        {
            _settingsFilePath = settingsFilePath;
        }
        else
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var appDir = string.IsNullOrWhiteSpace(localAppData)
                ? AppContext.BaseDirectory
                : Path.Combine(localAppData, "PersonalRAGSystem");
            _settingsFilePath = Path.Combine(appDir, "ai_settings.json");
        }

        LoadPersistedOverrides();
    }

    public AiRuntimeSettings GetSettings()
    {
        lock (_lock)
        {
            return new AiRuntimeSettings(_provider, _endpoint, _chatModel, _embeddingProvider, _embeddingModel);
        }
    }

    public async Task UpdateOllamaSettingsAsync(
        string endpoint,
        string chatModel,
        CancellationToken cancellationToken,
        string? embeddingProvider = null,
        string? embeddingModel = null)
    {
        if (string.IsNullOrWhiteSpace(endpoint) ||
            !Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("Ollama URL must be a valid http:// or https:// address.", nameof(endpoint));
        }

        if (string.IsNullOrWhiteSpace(chatModel))
            throw new ArgumentException("Model name is required.", nameof(chatModel));

        var normalizedEndpoint = uri.ToString().TrimEnd('/');
        var normalizedModel = chatModel.Trim();

        string resolvedEmbedProvider;
        string resolvedEmbedModel;

        lock (_lock)
        {
            _provider = "Ollama";
            _endpoint = normalizedEndpoint;
            _chatModel = normalizedModel;
            if (!string.IsNullOrWhiteSpace(embeddingProvider))
                _embeddingProvider = embeddingProvider.Trim();
            if (!string.IsNullOrWhiteSpace(embeddingModel))
                _embeddingModel = embeddingModel.Trim();

            resolvedEmbedProvider = _embeddingProvider;
            resolvedEmbedModel = _embeddingModel;
        }

        var dir = Path.GetDirectoryName(_settingsFilePath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var payload = new PersistedAiSettings("Ollama", normalizedEndpoint, normalizedModel, resolvedEmbedProvider, resolvedEmbedModel);
        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(_settingsFilePath, json, cancellationToken);
    }

    public async Task<AiHealthStatus> CheckHealthAsync(CancellationToken cancellationToken)
    {
        var current = GetSettings();

        if (string.Equals(current.Provider, "LocalDeterministic", StringComparison.OrdinalIgnoreCase))
            return new AiHealthStatus(true, "SYSTEM OK", "Local deterministic mode active.");

        if (!string.Equals(current.Provider, "Ollama", StringComparison.OrdinalIgnoreCase))
            return new AiHealthStatus(true, "SYSTEM OK", $"{current.Provider} ({current.ChatModel}) configured.");

        try
        {
            var client = _httpClientFactory.CreateClient("AiHealthClient");
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));

            var tagsUri = new Uri($"{current.Endpoint.TrimEnd('/')}/api/tags");
            var response = await client.GetAsync(tagsUri, timeoutCts.Token);
            if (!response.IsSuccessStatusCode)
            {
                return new AiHealthStatus(
                    false,
                    "OLLAMA ERROR",
                    $"Ollama returned HTTP {(int)response.StatusCode}.");
            }

            var payload = await response.Content.ReadFromJsonAsync<OllamaTagsResponse>(timeoutCts.Token);
            var models = payload?.Models ?? [];

            var isChatLoaded = models.Any(m => IsMatchingModel(m.Name, current.ChatModel));
            if (!isChatLoaded)
            {
                return new AiHealthStatus(
                    false,
                    "MODEL MISSING",
                    $"Chat model '{current.ChatModel}' was not found in Ollama.");
            }

            if (string.Equals(current.EmbeddingProvider, "Ollama", StringComparison.OrdinalIgnoreCase))
            {
                var isEmbedLoaded = models.Any(m => IsMatchingModel(m.Name, current.EmbeddingModel));
                if (!isEmbedLoaded)
                {
                    return new AiHealthStatus(
                        false,
                        "EMBED MODEL MISSING",
                        $"Embedding model '{current.EmbeddingModel}' was not found in Ollama. Run: ollama pull {current.EmbeddingModel}");
                }
            }

            return new AiHealthStatus(true, "SYSTEM OK", $"Ollama connected ({current.ChatModel}).");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new AiHealthStatus(false, "OLLAMA OFFLINE", "Timed out connecting to Ollama.");
        }
        catch (HttpRequestException)
        {
            return new AiHealthStatus(false, "OLLAMA OFFLINE", $"Cannot reach Ollama at {current.Endpoint}.");
        }
        catch (JsonException)
        {
            return new AiHealthStatus(false, "OLLAMA ERROR", "Unexpected response from Ollama /api/tags.");
        }
    }

    private static bool IsMatchingModel(string? installedName, string configuredModel)
    {
        if (string.IsNullOrWhiteSpace(installedName))
            return false;

        if (string.Equals(installedName, configuredModel, StringComparison.OrdinalIgnoreCase))
            return true;

        if (string.Equals(installedName, $"{configuredModel}:latest", StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }

    private void LoadPersistedOverrides()
    {
        if (!File.Exists(_settingsFilePath))
            return;

        try
        {
            var json = File.ReadAllText(_settingsFilePath);
            var saved = JsonSerializer.Deserialize<PersistedAiSettings>(json);
            if (saved is null)
                return;

            if (!string.IsNullOrWhiteSpace(saved.Provider))
                _provider = saved.Provider;

            if (!string.IsNullOrWhiteSpace(saved.Endpoint) && Uri.TryCreate(saved.Endpoint, UriKind.Absolute, out _))
                _endpoint = saved.Endpoint.TrimEnd('/');

            if (!string.IsNullOrWhiteSpace(saved.ChatModel))
                _chatModel = saved.ChatModel.Trim();

            if (!string.IsNullOrWhiteSpace(saved.EmbeddingProvider))
                _embeddingProvider = saved.EmbeddingProvider.Trim();

            if (!string.IsNullOrWhiteSpace(saved.EmbeddingModel))
                _embeddingModel = saved.EmbeddingModel.Trim();
        }
        catch
        {
            // Ignore malformed user settings file and fall back to appsettings.json defaults.
        }
    }

    private sealed record PersistedAiSettings(
        string? Provider,
        string? Endpoint,
        string? ChatModel,
        string? EmbeddingProvider,
        string? EmbeddingModel);

    private sealed record OllamaTagsResponse(
        [property: JsonPropertyName("models")] OllamaModelTag[]? Models);

    private sealed record OllamaModelTag(
        [property: JsonPropertyName("name")] string? Name);
}
