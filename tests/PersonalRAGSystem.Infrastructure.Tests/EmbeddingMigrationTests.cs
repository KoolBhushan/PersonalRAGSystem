using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PersonalRAGSystem.Application;
using PersonalRAGSystem.Application.Abstractions.AI;
using PersonalRAGSystem.Application.Abstractions.Ingestion;
using PersonalRAGSystem.Application.Features.Documents.Commands;
using PersonalRAGSystem.Infrastructure.Ingestion;
using PersonalRAGSystem.Infrastructure.Persistence;
using PersonalRAGSystem.Infrastructure.Persistence.Repositories;
using PersonalRAGSystem.Infrastructure.Time;
using PersonalRAGSystem.Infrastructure.VectorStore;

namespace PersonalRAGSystem.Infrastructure.Tests;

public sealed class EmbeddingMigrationTests
{
    [Fact]
    public async Task InitializeDatabaseAsync_UpgradesLegacySqliteSchema_WithEmbeddingColumns()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"rag_schema_upgrade_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "legacy.db");

        try
        {
            // Create a pre-Phase-2 SQLite schema lacking Embedding* columns
            await using (var conn = new SqliteConnection($"Data Source={dbPath}"))
            {
                await conn.OpenAsync();
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE Documents (
                        Id TEXT NOT NULL PRIMARY KEY,
                        Title TEXT NOT NULL,
                        FileName TEXT NOT NULL,
                        SourcePath TEXT NOT NULL UNIQUE,
                        Format INTEGER NOT NULL,
                        ContentHash TEXT NOT NULL,
                        Status INTEGER NOT NULL,
                        FailureReason TEXT NULL,
                        CreatedAtUtc TEXT NOT NULL,
                        LastIndexedAtUtc TEXT NULL,
                        AllowedRolesJson TEXT NOT NULL
                    );
                    CREATE TABLE DocumentChunks (
                        Id TEXT NOT NULL PRIMARY KEY,
                        DocumentId TEXT NOT NULL,
                        ChunkIndex INTEGER NOT NULL,
                        SectionReference TEXT NOT NULL,
                        PageNumber INTEGER NULL,
                        Content TEXT NOT NULL,
                        TokenEstimate INTEGER NOT NULL
                    );
                    CREATE TABLE VectorEntries (
                        ChunkId TEXT NOT NULL PRIMARY KEY,
                        DocumentId TEXT NOT NULL,
                        DocumentTitle TEXT NOT NULL,
                        SectionReference TEXT NOT NULL,
                        PageNumber INTEGER NULL,
                        Content TEXT NOT NULL,
                        EmbeddingBlob BLOB NOT NULL
                    );
                    """;
                await cmd.ExecuteNonQueryAsync();
            }

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Storage:ConnectionString"] = $"Data Source={dbPath}",
                    ["Ai:Provider"] = "LocalDeterministic",
                    ["Ai:EmbeddingProvider"] = "LocalDeterministic"
                })
                .Build();

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddApplication();
            services.AddInfrastructure(config);

            await using var sp = services.BuildServiceProvider();
            await sp.InitializeDatabaseAsync();

            await using var scope = sp.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<KnowledgeDbContext>();
            Assert.Equal(0, await db.Documents.CountAsync());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task SearchAsync_NeverMixesIncompatibleEmbeddingSpaces_AndSyncReplacesVectors()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"rag_embed_sync_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "embed.db");
        var filePath = Path.Combine(tempDir, "guide.md");
        await File.WriteAllTextAsync(filePath, "# Guide\n\nNeural embeddings improve semantic recall.");

        try
        {
            var options = new DbContextOptionsBuilder<KnowledgeDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;

            await using var dbContext = new KnowledgeDbContext(options);
            await dbContext.Database.EnsureCreatedAsync();

            var repo = new SqliteDocumentRepository(dbContext);
            var vectorStore = new SqliteHybridVectorStore(dbContext);
            var uow = new SqliteUnitOfWork(dbContext);
            var embedder = new DynamicTestEmbeddingService("LocalDeterministic", "deterministic-hash-v1", [1f, 0f, 0f]);

            var ingest = new IngestDocumentUseCase(
                repo,
                vectorStore,
                [new PlainTextAndMarkdownExtractor()],
                new SlidingWindowDocumentChunker(),
                embedder,
                new SystemDateTimeProvider(),
                uow);

            var ingested = await ingest.ExecuteAsync(new IngestDocumentCommand(filePath, ["Student"]), CancellationToken.None);

            // Switch to another model with different config key (even same dimensions!) -> search must not mix spaces
            embedder.Switch("Ollama", "nomic-embed-text", [0f, 1f, 0f]);
            var mismatchedResults = await vectorStore.SearchAsync(
                "semantic recall",
                [0f, 1f, 0f],
                [ingested.DocumentId],
                topK: 5,
                minimumScore: 0.0,
                expectedEmbeddingConfigKey: embedder.GetActiveModelDescriptor().ConfigKey,
                CancellationToken.None);

            Assert.Empty(mismatchedResults);

            // Run automatic embedding sync -> replaces vectors cleanly for the new model
            var sync = new SyncEmbeddingsWithActiveModelUseCase(repo, vectorStore, embedder, new SystemDateTimeProvider(), uow);
            var syncResult = await sync.ExecuteAsync(CancellationToken.None);

            Assert.Equal(1, syncResult.ReindexedDocuments);

            var syncedResults = await vectorStore.SearchAsync(
                "semantic recall",
                [0f, 1f, 0f],
                [ingested.DocumentId],
                topK: 5,
                minimumScore: 0.0,
                expectedEmbeddingConfigKey: embedder.GetActiveModelDescriptor().ConfigKey,
                CancellationToken.None);

            Assert.Single(syncedResults);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class DynamicTestEmbeddingService : IEmbeddingService
    {
        private string _provider;
        private string _model;
        private float[] _vector;

        public DynamicTestEmbeddingService(string provider, string model, float[] vector)
        {
            _provider = provider;
            _model = model;
            _vector = vector;
        }

        public void Switch(string provider, string model, float[] vector)
        {
            _provider = provider;
            _model = model;
            _vector = vector;
        }

        public EmbeddingModelDescriptor GetActiveModelDescriptor() =>
            new(_provider, _model, ModelVersion: null, Dimensions: _vector.Length);

        public Task<float[]> GenerateEmbeddingAsync(string text, CancellationToken cancellationToken) =>
            Task.FromResult(_vector);

        public Task<IReadOnlyList<float[]>> GenerateEmbeddingsAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<float[]>>(texts.Select(_ => _vector).ToArray());
    }
}
