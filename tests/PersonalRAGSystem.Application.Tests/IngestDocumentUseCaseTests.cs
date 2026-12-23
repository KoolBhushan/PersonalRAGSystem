using PersonalRAGSystem.Application.Abstractions.AI;
using PersonalRAGSystem.Application.Abstractions.Ingestion;
using PersonalRAGSystem.Application.Abstractions.Persistence;
using PersonalRAGSystem.Application.Abstractions.VectorStore;
using PersonalRAGSystem.Application.Features.Documents.Commands;
using PersonalRAGSystem.Domain.Entities;
using PersonalRAGSystem.Domain.Enums;
using PersonalRAGSystem.Domain.ValueObjects;

namespace PersonalRAGSystem.Application.Tests;

public sealed class IngestDocumentUseCaseTests
{
    [Fact]
    public async Task ExecuteAsync_ReusesEmbeddings_WhenDuplicateContentHashExistsAtDifferentPath()
    {
        var repo = new InMemoryDocumentRepository();
        var vectorStore = new InMemoryVectorStore();
        var clock = new StubDateTimeProvider(DateTimeOffset.UtcNow);
        var countingEmbedder = new CountingEmbeddingService();

        var extractor = new StubTextExtractor
        {
            OnExtract = path => new ExtractedDocument(
                Path.GetFileNameWithoutExtension(path),
                Path.GetFileName(path),
                DocumentFormat.Markdown,
                "shared-sha256-hash",
                [new ExtractedSegment("Intro", 1, "Shared policy content")])
        };

        var useCase = new IngestDocumentUseCase(
            repo,
            vectorStore,
            [extractor],
            new SimpleChunker(),
            countingEmbedder,
            clock);

        var first = await useCase.ExecuteAsync(new IngestDocumentCommand(@"C:\docs\a.md", ["Employee"]), CancellationToken.None);
        var second = await useCase.ExecuteAsync(new IngestDocumentCommand(@"C:\docs\b.md", ["Student"]), CancellationToken.None);

        Assert.False(first.ReusedDuplicateContent);
        Assert.True(second.ReusedDuplicateContent);
        Assert.Equal(1, countingEmbedder.BatchCallCount);
        Assert.Equal(2, repo.Store.Count);
        Assert.Equal(2, vectorStore.Records.Count);
    }

    [Fact]
    public async Task ExecuteAsync_SkipsUnchangedDocument_AndUpdatesRoles()
    {
        var repo = new InMemoryDocumentRepository();
        var vectorStore = new InMemoryVectorStore();
        var clock = new StubDateTimeProvider(DateTimeOffset.UtcNow);
        var countingEmbedder = new CountingEmbeddingService();

        var extractor = new StubTextExtractor
        {
            OnExtract = path => new ExtractedDocument(
                "Policy",
                Path.GetFileName(path),
                DocumentFormat.Markdown,
                "stable-hash",
                [new ExtractedSegment("Section 1", 1, "Policy details")])
        };

        var useCase = new IngestDocumentUseCase(
            repo,
            vectorStore,
            [extractor],
            new SimpleChunker(),
            countingEmbedder,
            clock);

        var first = await useCase.ExecuteAsync(new IngestDocumentCommand(@"C:\docs\policy.md", ["Employee"]), CancellationToken.None);
        var second = await useCase.ExecuteAsync(new IngestDocumentCommand(@"C:\docs\policy.md", ["Student"]), CancellationToken.None);

        Assert.False(first.WasSkippedUnchanged);
        Assert.True(second.WasSkippedUnchanged);
        Assert.Equal(1, countingEmbedder.BatchCallCount);
        Assert.Contains("Student", repo.Store[first.DocumentId].AllowedRoles);
    }

    [Fact]
    public async Task ExecuteAsync_ExcludesNonIndexedDocuments_FromAuthorizedSearch()
    {
        var repo = new InMemoryDocumentRepository();
        var pendingDoc = KnowledgeDocument.Create(
            "Pending Doc",
            "pending.md",
            @"C:\docs\pending.md",
            DocumentFormat.Markdown,
            "hash-pending",
            ["Student"],
            DateTimeOffset.UtcNow);

        await repo.AddAsync(pendingDoc, CancellationToken.None);

        var authorized = await repo.GetAuthorizedDocumentIdsAsync(
            new UserContext("u1", "Student User", ["Student"]),
            CancellationToken.None);

        Assert.Empty(authorized);
    }

    [Fact]
    public async Task ExecuteAsync_RollsBackViaUnitOfWork_WhenVectorWriteFails()
    {
        var repo = new InMemoryDocumentRepository();
        var failingVectorStore = new FailingVectorStore();
        var uow = new SnapshotRollbackUnitOfWork(repo);
        var clock = new StubDateTimeProvider(DateTimeOffset.UtcNow);

        var extractor = new StubTextExtractor
        {
            OnExtract = path => new ExtractedDocument(
                "Broken",
                "broken.md",
                DocumentFormat.Markdown,
                "hash-broken",
                [new ExtractedSegment("Section 1", 1, "Body text")])
        };

        var useCase = new IngestDocumentUseCase(
            repo,
            failingVectorStore,
            [extractor],
            new SimpleChunker(),
            new CountingEmbeddingService(),
            clock,
            uow);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            useCase.ExecuteAsync(new IngestDocumentCommand(@"C:\docs\broken.md", ["Student"]), CancellationToken.None));

        Assert.Empty(repo.Store);
    }

    private sealed class CountingEmbeddingService : IEmbeddingService
    {
        public int BatchCallCount { get; private set; }

        public Task<float[]> GenerateEmbeddingAsync(string text, CancellationToken cancellationToken) =>
            Task.FromResult(new[] { 1f, 0f, 0f });

        public Task<IReadOnlyList<float[]>> GenerateEmbeddingsAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken)
        {
            BatchCallCount++;
            return Task.FromResult<IReadOnlyList<float[]>>(texts.Select(_ => new[] { 1f, 0f, 0f }).ToArray());
        }
    }

    private sealed class FailingVectorStore : IVectorStore
    {
        public Task ReplaceDocumentVectorsAsync(Guid documentId, IReadOnlyList<VectorRecord> records, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Simulated vector persistence failure.");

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

    private sealed class SnapshotRollbackUnitOfWork : IUnitOfWork
    {
        private readonly InMemoryDocumentRepository _repo;

        public SnapshotRollbackUnitOfWork(InMemoryDocumentRepository repo) => _repo = repo;

        public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken)
        {
            var snapshot = _repo.Store.ToDictionary(kvp => kvp.Key, kvp => kvp.Value);
            try
            {
                await action(cancellationToken);
            }
            catch
            {
                _repo.Store.Clear();
                foreach (var kvp in snapshot)
                    _repo.Store[kvp.Key] = kvp.Value;
                throw;
            }
        }
    }
}
