using PersonalRAGSystem.Application.Abstractions.Ingestion;
using PersonalRAGSystem.Application.Features.Chat.Commands;
using PersonalRAGSystem.Application.Features.Documents.Commands;
using PersonalRAGSystem.Domain.Enums;
using PersonalRAGSystem.Domain.ValueObjects;

namespace PersonalRAGSystem.Application.Tests;

public sealed class AskQuestionUseCaseTests
{
    [Fact]
    public async Task ExecuteAsync_EnforcesAccessControlBeforeRetrieval_AndReturnsDontKnowWhenUnauthorized()
    {
        var repo = new InMemoryDocumentRepository();
        var vectorStore = new InMemoryVectorStore();
        var chat = new StubChatCompletionService();
        var userProvider = new StubUserContextProvider(new UserContext("u1", "Bob", ["Engineering"]));
        var clock = new StubDateTimeProvider(DateTimeOffset.UtcNow);

        var extractor = new StubTextExtractor
        {
            OnExtract = path => new ExtractedDocument(
                "Executive Compensation",
                "exec.md",
                DocumentFormat.Markdown,
                "hash-exec",
                [new Abstractions.Ingestion.ExtractedSegment("Section 1", 1, "Executive bonus policy is 20%.")])
        };

        var ingest = new IngestDocumentUseCase(
            repo,
            vectorStore,
            [extractor],
            new SimpleChunker(),
            new StubEmbeddingService(),
            clock);

        await ingest.ExecuteAsync(
            new IngestDocumentCommand(Path.Combine("docs", "exec.md"), ["HR", "Executive"]),
            CancellationToken.None);

        var ask = new AskQuestionUseCase(
            repo,
            vectorStore,
            new StubEmbeddingService(),
            chat,
            userProvider);

        // Unauthorized user should NOT trigger LLM call and should receive "I do not know".
        var unauthorizedResult = await ask.ExecuteAsync(
            new AskQuestionCommand("What is the executive bonus policy?"),
            CancellationToken.None);

        Assert.False(unauthorizedResult.HasGroundedSources);
        Assert.Empty(unauthorizedResult.Citations);
        Assert.Equal(AskQuestionUseCase.InsufficientKnowledgeMessage, unauthorizedResult.Answer);
        Assert.Equal(0, chat.CallCount);

        // Authorized HR user SHOULD retrieve the document and receive citations.
        userProvider.SetCurrentUser(new UserContext("u2", "Alice", ["HR"]));
        var authorizedResult = await ask.ExecuteAsync(
            new AskQuestionCommand("What is the executive bonus policy?"),
            CancellationToken.None);

        Assert.True(authorizedResult.HasGroundedSources);
        var citation = Assert.Single(authorizedResult.Citations);
        Assert.Equal("Executive Compensation", citation.DocumentTitle);
        Assert.Equal("Section 1", citation.SectionReference);
        Assert.Equal(1, citation.PageNumber);
        Assert.Equal(1, chat.CallCount);
    }

    [Fact]
    public async Task Reindex_RemovesStaleChunksFromVectorStore()
    {
        var repo = new InMemoryDocumentRepository();
        var vectorStore = new InMemoryVectorStore();
        var clock = new StubDateTimeProvider(DateTimeOffset.UtcNow);
        var version = 1;

        var extractor = new StubTextExtractor
        {
            OnExtract = _ => version == 1
                ? new ExtractedDocument(
                    "VPN Guide",
                    "vpn.md",
                    DocumentFormat.Markdown,
                    "hash-v1",
                    [new Abstractions.Ingestion.ExtractedSegment("Setup", 1, "Use legacy PPTP server.")])
                : new ExtractedDocument(
                    "VPN Guide",
                    "vpn.md",
                    DocumentFormat.Markdown,
                    "hash-v2",
                    [new Abstractions.Ingestion.ExtractedSegment("Setup", 1, "Use WireGuard SSO gateway.")])
        };

        var ingest = new IngestDocumentUseCase(
            repo,
            vectorStore,
            [extractor],
            new SimpleChunker(),
            new StubEmbeddingService(),
            clock);

        await ingest.ExecuteAsync(new IngestDocumentCommand(Path.Combine("docs", "vpn.md")), CancellationToken.None);
        Assert.Single(vectorStore.Records);
        Assert.Contains("PPTP", vectorStore.Records[0].Content);

        version = 2;
        await ingest.ExecuteAsync(new IngestDocumentCommand(Path.Combine("docs", "vpn.md")), CancellationToken.None);

        Assert.Single(vectorStore.Records);
        Assert.DoesNotContain("PPTP", vectorStore.Records[0].Content);
        Assert.Contains("WireGuard", vectorStore.Records[0].Content);
    }
}
