namespace PersonalRAGSystem.Application.Abstractions.AI;

public sealed record AiRuntimeSettings(
    string Provider,
    string Endpoint,
    string ChatModel);

public sealed record AiHealthStatus(
    bool IsHealthy,
    string StatusLabel,
    string Details);

/// <summary>
/// Manages runtime AI provider settings and checks whether the configured AI backend and model are ready.
/// </summary>
public interface IAiHealthAndSettingsService
{
    AiRuntimeSettings GetSettings();

    Task UpdateOllamaSettingsAsync(
        string endpoint,
        string chatModel,
        CancellationToken cancellationToken);

    Task<AiHealthStatus> CheckHealthAsync(CancellationToken cancellationToken);
}
