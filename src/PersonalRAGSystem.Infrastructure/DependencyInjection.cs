using PersonalRAGSystem.Application.Abstractions.AI;
using PersonalRAGSystem.Application.Abstractions.Ingestion;
using PersonalRAGSystem.Application.Abstractions.Persistence;
using PersonalRAGSystem.Application.Abstractions.Security;
using PersonalRAGSystem.Application.Abstractions.Time;
using PersonalRAGSystem.Application.Abstractions.VectorStore;
using PersonalRAGSystem.Infrastructure.AI;
using PersonalRAGSystem.Infrastructure.Ingestion;
using PersonalRAGSystem.Infrastructure.Options;
using PersonalRAGSystem.Infrastructure.Persistence;
using PersonalRAGSystem.Infrastructure.Persistence.Repositories;
using PersonalRAGSystem.Infrastructure.Security;
using PersonalRAGSystem.Infrastructure.Time;
using PersonalRAGSystem.Infrastructure.VectorStore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace PersonalRAGSystem.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<StorageOptions>()
            .Bind(configuration.GetSection(StorageOptions.SectionName))
            .Validate(o => !string.IsNullOrWhiteSpace(o.ConnectionString), "Storage ConnectionString is required.")
            .ValidateOnStart();

        services.AddOptions<AiOptions>()
            .Bind(configuration.GetSection(AiOptions.SectionName))
            .Validate(o => o.RequestTimeoutSeconds is >= 5 and <= 300, "Ai RequestTimeoutSeconds must be between 5 and 300.")
            .Validate(o => string.Equals(o.Provider, "LocalDeterministic", StringComparison.OrdinalIgnoreCase)
                        || Uri.TryCreate(o.Endpoint, UriKind.Absolute, out _),
                "Ai Endpoint must be a valid absolute URI for remote/local HTTP providers.")
            .ValidateOnStart();

        services.AddHttpClient("AiHttpClient", (sp, client) =>
        {
            var aiOptions = sp.GetRequiredService<IOptions<AiOptions>>().Value;
            if (Uri.TryCreate(aiOptions.Endpoint, UriKind.Absolute, out var uri))
                client.BaseAddress = uri;
            client.Timeout = TimeSpan.FromSeconds(aiOptions.RequestTimeoutSeconds);
        });

        services.AddHttpClient("AiHealthClient", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(5);
        });

        services.AddSingleton<RuntimeAiHealthAndSettingsService>();
        services.AddSingleton<IAiHealthAndSettingsService>(sp => sp.GetRequiredService<RuntimeAiHealthAndSettingsService>());

        services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(sp =>
        {
            var aiOptions = sp.GetRequiredService<IOptions<AiOptions>>().Value;
            var httpFactory = sp.GetRequiredService<IHttpClientFactory>();
            var runtimeSettings = sp.GetRequiredService<RuntimeAiHealthAndSettingsService>();
            var current = runtimeSettings.GetSettings();

            if (string.Equals(current.EmbeddingProvider, "OpenAICompatible", StringComparison.OrdinalIgnoreCase))
                return new OpenAICompatibleEmbeddingGenerator(httpFactory.CreateClient("AiHttpClient"), current.EmbeddingModel, aiOptions.ApiKey);

            var deterministic = new DeterministicEmbeddingGenerator();
            var ollama = new OllamaEmbeddingGenerator(
                httpFactory.CreateClient("AiHttpClient"),
                () =>
                {
                    var s = runtimeSettings.GetSettings();
                    return (s.Endpoint, s.EmbeddingModel);
                });

            return new DynamicEmbeddingGenerator(runtimeSettings, deterministic, ollama);
        });

        services.AddSingleton<IChatClient>(sp =>
        {
            var aiOptions = sp.GetRequiredService<IOptions<AiOptions>>().Value;
            var httpFactory = sp.GetRequiredService<IHttpClientFactory>();
            var runtimeSettings = sp.GetRequiredService<RuntimeAiHealthAndSettingsService>();
            var current = runtimeSettings.GetSettings();

            return current.Provider.ToLowerInvariant() switch
            {
                "ollama" => new OllamaChatClient(
                    httpFactory.CreateClient("AiHttpClient"),
                    () =>
                    {
                        var s = runtimeSettings.GetSettings();
                        return (s.Endpoint, s.ChatModel);
                    }),
                "openaicompatible" => new OpenAICompatibleChatClient(httpFactory.CreateClient("AiHttpClient"), current.ChatModel, aiOptions.ApiKey),
                _ => new DeterministicGroundedChatClient()
            };
        });

        services.AddSingleton<IEmbeddingService, MeaiEmbeddingService>();
        services.AddSingleton<IChatCompletionService, MeaiChatCompletionService>();

        services.AddDbContext<KnowledgeDbContext>((sp, options) =>
        {
            var storageOptions = sp.GetRequiredService<IOptions<StorageOptions>>().Value;
            var resolvedConnectionString = ResolveCrossPlatformSqliteConnectionString(storageOptions.ConnectionString);
            options.UseSqlite(resolvedConnectionString);
        });

        services.AddScoped<IDocumentRepository, SqliteDocumentRepository>();
        services.AddScoped<IVectorStore, SqliteHybridVectorStore>();

        services.AddSingleton<ITextExtractor, PlainTextAndMarkdownExtractor>();
        services.AddSingleton<ITextExtractor, PdfTextExtractor>();
        services.AddSingleton<ITextExtractor, DocxTextExtractor>();
        services.AddSingleton<ITextExtractor, JsonTextExtractor>();
        services.AddSingleton<IDocumentChunker, SlidingWindowDocumentChunker>();

        services.AddSingleton<IUserContextProvider, InMemoryUserContextProvider>();
        services.AddSingleton<IRoleCatalogService, FileRoleCatalogService>();
        services.AddSingleton<IDateTimeProvider, SystemDateTimeProvider>();

        return services;
    }

    public static async Task InitializeDatabaseAsync(
        this IServiceProvider serviceProvider,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);

        await using var scope = serviceProvider.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<KnowledgeDbContext>();
        await dbContext.Database.EnsureCreatedAsync(cancellationToken);

        // Warm up EF Core SQLite query plan & connection pool so the first user query is fast.
        _ = await dbContext.Documents.AsNoTracking().CountAsync(cancellationToken);
    }

    /// <summary>
    /// Resolves relative SQLite DataSource paths into LocalApplicationData so packaged apps
    /// on macOS/Linux do not fail attempting to write inside read-only bundle directories.
    /// </summary>
    public static string ResolveCrossPlatformSqliteConnectionString(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            return connectionString;

        var builder = new SqliteConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(builder.DataSource) ||
            string.Equals(builder.DataSource, ":memory:", StringComparison.OrdinalIgnoreCase) ||
            Path.IsPathRooted(builder.DataSource))
        {
            return builder.ConnectionString;
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
            return builder.ConnectionString;

        var appDir = Path.Combine(localAppData, "PersonalRAGSystem");
        Directory.CreateDirectory(appDir);

        builder.DataSource = Path.Combine(appDir, builder.DataSource);
        return builder.ConnectionString;
    }
}
