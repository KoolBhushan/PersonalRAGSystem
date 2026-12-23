using PersonalRAGSystem.Application.Abstractions.AI;
using PersonalRAGSystem.Application.Abstractions.Ingestion;
using PersonalRAGSystem.Application.Features.Documents.Commands;
using PersonalRAGSystem.Domain.Enums;

namespace PersonalRAGSystem.Application.Tests;

public sealed class EmbeddingManagementTests
{
    [Fact]
    public async Task IngestDocument_DoesNotSkipUnchangedFile_WhenEmbeddingModelChanges()
    {
        var repo = new InMemoryDocumentRepository();
        var vectorStore = new InMemoryVectorStore();
        var clock = new StubDateTimeProvider(DateTimeOffset.UtcNow);
        var embedder = new SwitchableEmbeddingService("LocalDeterministic", "deterministic-hash-v1", [1f, 0f]);

        var extractor = new StubTextExtractor
        {
            OnExtract = path => new ExtractedDocument(
                "Handbook",
                Path.GetFileName(path),
                DocumentFormat.Markdown,
                "constant-file-hash",
                [new ExtractedSegment("Section 1", 1, "Employee leave policy details")])
        };

        var ingest = new IngestDocumentUseCase(repo, vectorStore, [extractor], new SimpleChunker(), embedder, clock);

        var first = await ingest.ExecuteAsync(new IngestDocumentCommand(@"C:\docs\handbook.md", ["Employee"]), CancellationToken.None);
        Assert.False(first.WasSkippedUnchanged);

        // Same file, same content hash, same embedding model -> skipped
        var second = await ingest.ExecuteAsync(new IngestDocumentCommand(@"C:\docs\handbook.md"), CancellationToken.None);
        Assert.True(second.WasSkippedUnchanged);

        // Switch embedding model -> unchanged file must be re-embedded
        embedder.Switch("Ollama", "nomic-embed-text", [0f, 1f, 0f]);
        var third = await ingest.ExecuteAsync(new IngestDocumentCommand(@"C:\docs\handbook.md"), CancellationToken.None);
        Assert.False(third.WasSkippedUnchanged);

        var stored = repo.Store[first.DocumentId];
        Assert.Equal("Ollama", stored.EmbeddingProvider);
        Assert.Equal("nomic-embed-text", stored.EmbeddingModel);
        Assert.Equal(3, stored.EmbeddingDimensions);
    }

    [Fact]
    public async Task SyncEmbeddingsWithActiveModel_ReindexesMismatchedDocuments_AndPreservesRolesAndMetadata()
    {
        var repo = new InMemoryDocumentRepository();
        var vectorStore = new InMemoryVectorStore();
        var clock = new StubDateTimeProvider(DateTimeOffset.UtcNow);
        var embedder = new SwitchableEmbeddingService("LocalDeterministic", "deterministic-hash-v1", [1f, 0f]);

        var extractor = new StubTextExtractor
        {
            OnExtract = path => new ExtractedDocument(
                "HR Policy",
                "hr.md",
                DocumentFormat.Markdown,
                "hr-hash",
                [new ExtractedSegment("Leave", 2, "Annual leave entitlement is 12 days.")])
        };

        var ingest = new IngestDocumentUseCase(repo, vectorStore, [extractor], new SimpleChunker(), embedder, clock);
        var ingested = await ingest.ExecuteAsync(new IngestDocumentCommand(@"C:\docs\hr.md", ["HR", "Employee"]), CancellationToken.None);

        // Simulate switching only embedding model
        embedder.Switch("Ollama", "nomic-embed-text", [0.2f, 0.8f, 0.1f, 0.4f]);

        var sync = new SyncEmbeddingsWithActiveModelUseCase(repo, vectorStore, embedder, clock);
        var result = await sync.ExecuteAsync(CancellationToken.None);

        Assert.Equal(1, result.CheckedDocuments);
        Assert.Equal(1, result.MismatchedDocuments);
        Assert.Equal(1, result.ReindexedDocuments);
        Assert.Empty(result.FailedDocuments);

        var updatedDoc = repo.Store[ingested.DocumentId];
        Assert.Equal("Ollama", updatedDoc.EmbeddingProvider);
        Assert.Equal("nomic-embed-text", updatedDoc.EmbeddingModel);
        Assert.Equal(4, updatedDoc.EmbeddingDimensions);
        Assert.False(updatedDoc.RequiresReindex);
        Assert.Contains("HR", updatedDoc.AllowedRoles);
        Assert.Contains("Employee", updatedDoc.AllowedRoles);
        Assert.Equal("ollama:nomic-embed-text", vectorStore.Records.Single().EmbeddingConfigKey);
    }

    [Fact]
    public async Task SyncEmbeddingsWithActiveModel_DoesNothing_WhenEmbeddingConfigMatches()
    {
        var repo = new InMemoryDocumentRepository();
        var vectorStore = new InMemoryVectorStore();
        var clock = new StubDateTimeProvider(DateTimeOffset.UtcNow);
        var embedder = new SwitchableEmbeddingService("Ollama", "nomic-embed-text", [0.1f, 0.9f]);

        var extractor = new StubTextExtractor
        {
            OnExtract = path => new ExtractedDocument(
                "Notes",
                "notes.md",
                DocumentFormat.Markdown,
                "notes-hash",
                [new ExtractedSegment("S1", 1, "Architecture notes")])
        };

        var ingest = new IngestDocumentUseCase(repo, vectorStore, [extractor], new SimpleChunker(), embedder, clock);
        await ingest.ExecuteAsync(new IngestDocumentCommand(@"C:\docs\notes.md"), CancellationToken.None);

        var callsBefore = embedder.BatchCalls;
        var sync = new SyncEmbeddingsWithActiveModelUseCase(repo, vectorStore, embedder, clock);
        var result = await sync.ExecuteAsync(CancellationToken.None);

        Assert.Equal(0, result.MismatchedDocuments);
        Assert.Equal(0, result.ReindexedDocuments);
        Assert.Equal(callsBefore, embedder.BatchCalls);
    }

    private sealed class SwitchableEmbeddingService : IEmbeddingService
    {
        private string _provider;
        private string _model;
        private float[] _vector;

        public int BatchCalls { get; private set; }

        public SwitchableEmbeddingService(string provider, string model, float[] vector)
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

        public Task<IReadOnlyList<float[]>> GenerateEmbeddingsAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken)
        {
            BatchCalls++;
            return Task.FromResult<IReadOnlyList<float[]>>(texts.Select(_ => _vector).ToArray());
        }
    }
}
