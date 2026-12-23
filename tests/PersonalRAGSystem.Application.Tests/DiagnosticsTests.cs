using PersonalRAGSystem.Application.Abstractions.AI;
using PersonalRAGSystem.Application.Abstractions.Diagnostics;
using PersonalRAGSystem.Application.Abstractions.Ingestion;
using PersonalRAGSystem.Application.Features.Chat.Commands;
using PersonalRAGSystem.Application.Features.Documents.Commands;
using PersonalRAGSystem.Domain.Enums;
using PersonalRAGSystem.Domain.ValueObjects;

namespace PersonalRAGSystem.Application.Tests;

public sealed class DiagnosticsTests
{
    [Fact]
    public async Task IngestAndAsk_EmitStructuredDiagnostics_WithoutExposingRawContent()
    {
        var repo = new InMemoryDocumentRepository();
        var vectorStore = new InMemoryVectorStore();
        var clock = new StubDateTimeProvider(DateTimeOffset.UtcNow);
        var userContext = new StubUserContextProvider(new UserContext("u1", "Student", ["Student"]));
        var sink = new CapturingDiagnosticsSink();

        var extractor = new StubTextExtractor
        {
            OnExtract = path => new ExtractedDocument(
                "Leave Policy",
                "leave.md",
                DocumentFormat.Markdown,
                "leave-hash",
                [new ExtractedSegment("Section 1", 1, "Employees receive 12 casual leaves per year.")])
        };

        var ingest = new IngestDocumentUseCase(
            repo,
            vectorStore,
            [extractor],
            new SimpleChunker(),
            new StubEmbeddingService(),
            clock,
            diagnosticsSink: sink);

        var ingestResult = await ingest.ExecuteAsync(new IngestDocumentCommand(@"C:\docs\leave.md", ["Student"]), CancellationToken.None);

        Assert.NotNull(ingestResult.Diagnostics);
        Assert.Single(sink.Ingestions);
        Assert.Equal(1, ingestResult.Diagnostics!.ChunkCount);

        var ask = new AskQuestionUseCase(
            repo,
            vectorStore,
            new StubEmbeddingService(),
            new StubChatCompletionService(),
            userContext,
            diagnosticsSink: sink);

        var askResult = await ask.ExecuteAsync(new AskQuestionCommand("How many casual leaves?"), CancellationToken.None);

        Assert.NotNull(askResult.Diagnostics);
        Assert.Single(sink.Queries);
        Assert.Equal(1, askResult.Diagnostics!.RetrievedChunkCount);
        Assert.Equal(GroundingStatus.Grounded, askResult.Diagnostics.GroundingStatus);
    }

    private sealed class CapturingDiagnosticsSink : IRagDiagnosticsSink
    {
        public List<IngestionDiagnostics> Ingestions { get; } = [];
        public List<QueryDiagnostics> Queries { get; } = [];

        public void RecordIngestion(IngestionDiagnostics diagnostics) => Ingestions.Add(diagnostics);
        public void RecordQuery(QueryDiagnostics diagnostics) => Queries.Add(diagnostics);
    }
}
