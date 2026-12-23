using PersonalRAGSystem.Application.Abstractions.AI;
using PersonalRAGSystem.Application.Abstractions.Diagnostics;
using PersonalRAGSystem.Application.Abstractions.Ingestion;
using PersonalRAGSystem.Application.Abstractions.Persistence;
using PersonalRAGSystem.Application.Abstractions.Security;
using PersonalRAGSystem.Application.Abstractions.Time;
using PersonalRAGSystem.Application.Abstractions.VectorStore;
using PersonalRAGSystem.Infrastructure.AI;
using PersonalRAGSystem.Infrastructure.Diagnostics;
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

        services.AddOptions<RetrievalOptions>()
            .Bind(configuration.GetSection(RetrievalOptions.SectionName));

        services.AddOptions<ChunkingSettings>()
            .Bind(configuration.GetSection(ChunkingSettings.SectionName))
            .Validate(o => o.MaxCharacters >= 100 && o.OverlapCharacters >= 0 && o.OverlapCharacters < o.MaxCharacters,
                "Invalid Chunking configuration.");

        services.AddSingleton(sp => sp.GetRequiredService<IOptions<ChunkingSettings>>().Value.ToDomainOptions());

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
        services.AddScoped<IConversationRepository, SqliteConversationRepository>();
        services.AddScoped<IVectorStore, SqliteHybridVectorStore>();
        services.AddScoped<IUnitOfWork, SqliteUnitOfWork>();
        services.AddScoped<IDocumentAuthorizationService, DocumentAuthorizationService>();

        services.AddSingleton<ITextExtractor, PlainTextAndMarkdownExtractor>();
        services.AddSingleton<ITextExtractor, PdfTextExtractor>();
        services.AddSingleton<ITextExtractor, DocxTextExtractor>();
        services.AddSingleton<ITextExtractor, JsonTextExtractor>();
        services.AddSingleton<IDocumentChunker, SlidingWindowDocumentChunker>();

        services.AddSingleton<IUserContextProvider, InMemoryUserContextProvider>();
        services.AddSingleton<IRoleCatalogService, FileRoleCatalogService>();
        services.AddSingleton<IDateTimeProvider, SystemDateTimeProvider>();
        services.AddSingleton<IRagDiagnosticsSink, StructuredRagDiagnosticsSink>();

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
        await EnsureSchemaUpToDateAsync(dbContext, cancellationToken);

        // Warm up EF Core SQLite query plan & connection pool so the first user query is fast.
        _ = await dbContext.Documents.AsNoTracking().CountAsync(cancellationToken);
    }

    private static async Task EnsureSchemaUpToDateAsync(
        KnowledgeDbContext dbContext,
        CancellationToken cancellationToken)
    {
        var documentColumns = await GetTableColumnsAsync(dbContext, "Documents", cancellationToken);
        await AddColumnIfMissingAsync(dbContext, documentColumns, "Documents", "EmbeddingProvider", "TEXT NULL", cancellationToken);
        await AddColumnIfMissingAsync(dbContext, documentColumns, "Documents", "EmbeddingModel", "TEXT NULL", cancellationToken);
        await AddColumnIfMissingAsync(dbContext, documentColumns, "Documents", "EmbeddingModelVersion", "TEXT NULL", cancellationToken);
        await AddColumnIfMissingAsync(dbContext, documentColumns, "Documents", "EmbeddingDimensions", "INTEGER NULL", cancellationToken);
        await AddColumnIfMissingAsync(dbContext, documentColumns, "Documents", "EmbeddingConfigKey", "TEXT NULL", cancellationToken);
        await AddColumnIfMissingAsync(dbContext, documentColumns, "Documents", "RequiresReindex", "INTEGER NOT NULL DEFAULT 0", cancellationToken);

        var vectorColumns = await GetTableColumnsAsync(dbContext, "VectorEntries", cancellationToken);
        await AddColumnIfMissingAsync(dbContext, vectorColumns, "VectorEntries", "EmbeddingConfigKey", "TEXT NULL", cancellationToken);
        await AddColumnIfMissingAsync(dbContext, vectorColumns, "VectorEntries", "EmbeddingDimensions", "INTEGER NOT NULL DEFAULT 0", cancellationToken);

        await dbContext.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "Conversations" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_Conversations" PRIMARY KEY,
                "UserId" TEXT NOT NULL,
                "Title" TEXT NOT NULL,
                "CreatedAtUtc" TEXT NOT NULL,
                "UpdatedAtUtc" TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_Conversations_UserId" ON "Conversations" ("UserId");
            CREATE TABLE IF NOT EXISTS "ConversationMessages" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_ConversationMessages" PRIMARY KEY,
                "ConversationId" TEXT NOT NULL,
                "UserId" TEXT NOT NULL,
                "Role" INTEGER NOT NULL,
                "Content" TEXT NOT NULL,
                "RewrittenQuery" TEXT NULL,
                "TimestampUtc" TEXT NOT NULL,
                "ReferencedDocumentIdsJson" TEXT NOT NULL,
                CONSTRAINT "FK_ConversationMessages_Conversations_ConversationId" FOREIGN KEY ("ConversationId") REFERENCES "Conversations" ("Id") ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS "IX_ConversationMessages_ConversationId_TimestampUtc" ON "ConversationMessages" ("ConversationId", "TimestampUtc");
            """,
            cancellationToken);
    }

    private static async Task<HashSet<string>> GetTableColumnsAsync(
        KnowledgeDbContext dbContext,
        string tableName,
        CancellationToken cancellationToken)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var connection = dbContext.Database.GetDbConnection();
        var shouldClose = connection.State != System.Data.ConnectionState.Open;
        if (shouldClose)
            await connection.OpenAsync(cancellationToken);

        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = $"PRAGMA table_info('{tableName}');";
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (!reader.IsDBNull(1))
                    columns.Add(reader.GetString(1));
            }
        }
        finally
        {
            if (shouldClose)
                await connection.CloseAsync();
        }

        return columns;
    }

    private static async Task AddColumnIfMissingAsync(
        KnowledgeDbContext dbContext,
        HashSet<string> existingColumns,
        string tableName,
        string columnName,
        string columnDefinition,
        CancellationToken cancellationToken)
    {
        if (existingColumns.Contains(columnName))
            return;

        var sql = $"ALTER TABLE \"{tableName}\" ADD COLUMN \"{columnName}\" {columnDefinition};";
        await dbContext.Database.ExecuteSqlRawAsync(sql, cancellationToken);
        existingColumns.Add(columnName);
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
