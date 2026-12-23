using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PersonalRAGSystem.Application.Abstractions.AI;
using PersonalRAGSystem.Application.Abstractions.Ingestion;
using PersonalRAGSystem.Application.Abstractions.VectorStore;
using PersonalRAGSystem.Application.Features.Documents.Commands;
using PersonalRAGSystem.Infrastructure.Ingestion;
using PersonalRAGSystem.Infrastructure.Persistence;
using PersonalRAGSystem.Infrastructure.Persistence.Repositories;
using PersonalRAGSystem.Infrastructure.Time;
using PersonalRAGSystem.Infrastructure.VectorStore;

namespace PersonalRAGSystem.Infrastructure.Tests;

public sealed class AtomicIngestionTests
{
    [Fact]
    public async Task ExecuteAsync_RollsBackSqliteTransaction_WhenVectorStoreFailsMidIngestion()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"rag_tx_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "test.db");
        var filePath = Path.Combine(tempDir, "sample.md");
        await File.WriteAllTextAsync(filePath, "# Title\n\nSome important enterprise text.");

        try
        {
            var options = new DbContextOptionsBuilder<KnowledgeDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;

            await using var dbContext = new KnowledgeDbContext(options);
            await dbContext.Database.EnsureCreatedAsync();

            var repo = new SqliteDocumentRepository(dbContext);
            var uow = new SqliteUnitOfWork(dbContext);
            var throwingVectorStore = new ThrowingVectorStore();

            var useCase = new IngestDocumentUseCase(
                repo,
                throwingVectorStore,
                [new PlainTextAndMarkdownExtractor()],
                new SlidingWindowDocumentChunker(),
                new FixedEmbeddingService(),
                new SystemDateTimeProvider(),
                uow);

            await Assert.ThrowsAsync<IOException>(() =>
                useCase.ExecuteAsync(new IngestDocumentCommand(filePath, ["Student"]), CancellationToken.None));

            Assert.Equal(0, await dbContext.Documents.CountAsync());
            Assert.Equal(0, await dbContext.Chunks.CountAsync());
            Assert.Equal(0, await dbContext.VectorEntries.CountAsync());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ExecuteAsync_RollsBackSqliteTransaction_WhenCancelledDuringPersistence()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"rag_cancel_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "test.db");
        var filePath = Path.Combine(tempDir, "sample.md");
        await File.WriteAllTextAsync(filePath, "# Title\n\nContent that will be cancelled before commit.");

        try
        {
            var options = new DbContextOptionsBuilder<KnowledgeDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;

            await using var dbContext = new KnowledgeDbContext(options);
            await dbContext.Database.EnsureCreatedAsync();

            using var cts = new CancellationTokenSource();
            var repo = new SqliteDocumentRepository(dbContext);
            var uow = new SqliteUnitOfWork(dbContext);
            var cancellingVectorStore = new CancellingVectorStore(cts);

            var useCase = new IngestDocumentUseCase(
                repo,
                cancellingVectorStore,
                [new PlainTextAndMarkdownExtractor()],
                new SlidingWindowDocumentChunker(),
                new FixedEmbeddingService(),
                new SystemDateTimeProvider(),
                uow);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                useCase.ExecuteAsync(new IngestDocumentCommand(filePath, ["Student"]), cts.Token));

            Assert.Equal(0, await dbContext.Documents.CountAsync());
            Assert.Equal(0, await dbContext.Chunks.CountAsync());
            Assert.Equal(0, await dbContext.VectorEntries.CountAsync());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ExecuteAsync_CommitsAndReusesDuplicateEmbeddingsAtomicallyInSqlite()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"rag_dup_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "test.db");
        var fileA = Path.Combine(tempDir, "a.md");
        var fileB = Path.Combine(tempDir, "b.md");
        const string content = "# Leave Policy\n\nEmployees receive 12 casual leaves per year.";
        await File.WriteAllTextAsync(fileA, content);
        await File.WriteAllTextAsync(fileB, content);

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
            var embedder = new FixedEmbeddingService();

            var useCase = new IngestDocumentUseCase(
                repo,
                vectorStore,
                [new PlainTextAndMarkdownExtractor()],
                new SlidingWindowDocumentChunker(),
                embedder,
                new SystemDateTimeProvider(),
                uow);

            var r1 = await useCase.ExecuteAsync(new IngestDocumentCommand(fileA, ["Student"]), CancellationToken.None);
            var r2 = await useCase.ExecuteAsync(new IngestDocumentCommand(fileB, ["Student"]), CancellationToken.None);

            Assert.False(r1.ReusedDuplicateContent);
            Assert.True(r2.ReusedDuplicateContent);
            Assert.Equal(1, embedder.BatchCalls);
            Assert.Equal(2, await dbContext.Documents.CountAsync());
            Assert.Equal(2, await dbContext.Chunks.CountAsync());
            Assert.Equal(2, await dbContext.VectorEntries.CountAsync());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class FixedEmbeddingService : IEmbeddingService
    {
        public int BatchCalls { get; private set; }

        public Task<float[]> GenerateEmbeddingAsync(string text, CancellationToken cancellationToken) =>
            Task.FromResult(new[] { 0.5f, 0.5f, 0.5f });

        public Task<IReadOnlyList<float[]>> GenerateEmbeddingsAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken)
        {
            BatchCalls++;
            return Task.FromResult<IReadOnlyList<float[]>>(texts.Select(_ => new[] { 0.5f, 0.5f, 0.5f }).ToArray());
        }
    }

    private sealed class ThrowingVectorStore : IVectorStore
    {
        public Task ReplaceDocumentVectorsAsync(Guid documentId, IReadOnlyList<VectorRecord> records, CancellationToken cancellationToken) =>
            throw new IOException("Simulated disk write error during vector persistence.");

        public Task<IReadOnlyList<VectorRecord>> GetByDocumentIdAsync(Guid documentId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<VectorRecord>>([]);

        public Task DeleteByDocumentIdAsync(Guid documentId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<IReadOnlyList<VectorSearchResult>> SearchAsync(
            string queryText,
            float[] queryEmbedding,
            IReadOnlyCollection<Guid> allowedDocumentIds,
            int topK,
            double minimumScore,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<VectorSearchResult>>([]);
    }

    private sealed class CancellingVectorStore : IVectorStore
    {
        private readonly CancellationTokenSource _cts;

        public CancellingVectorStore(CancellationTokenSource cts) => _cts = cts;

        public Task ReplaceDocumentVectorsAsync(Guid documentId, IReadOnlyList<VectorRecord> records, CancellationToken cancellationToken)
        {
            _cts.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<VectorRecord>> GetByDocumentIdAsync(Guid documentId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<VectorRecord>>([]);

        public Task DeleteByDocumentIdAsync(Guid documentId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<IReadOnlyList<VectorSearchResult>> SearchAsync(
            string queryText,
            float[] queryEmbedding,
            IReadOnlyCollection<Guid> allowedDocumentIds,
            int topK,
            double minimumScore,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<VectorSearchResult>>([]);
    }
}
