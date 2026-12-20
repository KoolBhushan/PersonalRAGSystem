using PersonalRAGSystem.Application.Abstractions.Ingestion;
using PersonalRAGSystem.Application.Features.Documents.Commands;
using PersonalRAGSystem.Domain.Enums;

namespace PersonalRAGSystem.Application.Tests;

public sealed class IngestDocumentsBatchUseCaseTests
{
    [Fact]
    public async Task ExecuteAsync_IngestsMultipleFiles_AndContinuesPastIndividualFailures()
    {
        var repo = new InMemoryDocumentRepository();
        var vectorStore = new InMemoryVectorStore();
        var clock = new StubDateTimeProvider(DateTimeOffset.UtcNow);

        var extractor = new StubTextExtractor
        {
            OnExtract = path => new ExtractedDocument(
                Path.GetFileNameWithoutExtension(path),
                Path.GetFileName(path),
                DocumentFormat.Markdown,
                $"hash-{Path.GetFileName(path)}",
                [new ExtractedSegment("Section 1", 1, $"Content from {Path.GetFileName(path)}")])
        };

        var singleIngest = new IngestDocumentUseCase(
            repo,
            vectorStore,
            [extractor],
            new SimpleChunker(),
            new StubEmbeddingService(),
            clock);

        var batchIngest = new IngestDocumentsBatchUseCase(singleIngest);

        var result = await batchIngest.ExecuteAsync(
            new IngestDocumentsBatchCommand(
                [Path.Combine("docs", "guide1.md"), Path.Combine("docs", "unsupported.xyz"), Path.Combine("docs", "guide2.md")],
                ["Employee"]),
            CancellationToken.None);

        Assert.Equal(3, result.TotalFiles);
        Assert.Equal(2, result.IndexedCount);
        Assert.Equal(0, result.SkippedUnchangedCount);
        Assert.Equal(2, result.TotalChunksIndexed);
        var failure = Assert.Single(result.Failures);
        Assert.Equal("unsupported.xyz", failure.FileName);
        Assert.Equal(2, repo.Store.Count);
        Assert.Equal(2, vectorStore.Records.Count);
    }
}
