using System.Net;
using System.Text;
using PersonalRAGSystem.Application.Abstractions.AI;
using PersonalRAGSystem.Application.Features.Chat.Commands;
using PersonalRAGSystem.Application.Features.Documents.Commands;
using PersonalRAGSystem.Domain.ValueObjects;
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
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace PersonalRAGSystem.Infrastructure.Tests;

public sealed class AiIntegrationTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly KnowledgeDbContext _dbContext;

    public AiIntegrationTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<KnowledgeDbContext>()
            .UseSqlite(_connection)
            .Options;

        _dbContext = new KnowledgeDbContext(options);
        _dbContext.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _dbContext.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task MeaiChatCompletionService_IncludesCitations_AndSaysIDontKnowWhenEmpty()
    {
        var chatClient = new DeterministicGroundedChatClient();
        var service = new MeaiChatCompletionService(chatClient, NullLogger<MeaiChatCompletionService>.Instance);

        var emptyResult = await service.GenerateGroundedAnswerAsync(
            new GroundedAnswerRequest("What is the WiFi password?", []),
            CancellationToken.None);

        Assert.Contains("do not know", emptyResult.Answer, StringComparison.OrdinalIgnoreCase);

        var groundedResult = await service.GenerateGroundedAnswerAsync(
            new GroundedAnswerRequest(
                "How many PTO days?",
                [new GroundedContextItem(Guid.NewGuid(), "HR Handbook", "Leave Policy", 4, "Employees receive 20 PTO days per year.", 0.92)]),
            CancellationToken.None);

        Assert.Contains("20 PTO days", groundedResult.Answer);
        Assert.DoesNotContain("[HR Handbook | Leave Policy, p.4]", groundedResult.Answer);
    }

    [Fact]
    public async Task EndToEndRagPipeline_IngestsMarkdown_AndAnswersWithCitations()
    {
        var repo = new SqliteDocumentRepository(_dbContext);
        var vectorStore = new SqliteHybridVectorStore(_dbContext);
        var embeddingService = new MeaiEmbeddingService(
            new DeterministicEmbeddingGenerator(),
            NullLogger<MeaiEmbeddingService>.Instance);
        var chatService = new MeaiChatCompletionService(
            new DeterministicGroundedChatClient(),
            NullLogger<MeaiChatCompletionService>.Instance);
        var userProvider = new InMemoryUserContextProvider();
        userProvider.SetCurrentUser(new UserContext("u1", "Alice", ["Employee"]));

        var tempFile = Path.Combine(Path.GetTempPath(), $"eka_e2e_{Guid.NewGuid():N}.md");
        try
        {
            await File.WriteAllTextAsync(
                tempFile,
                "# IT Security Policy\n\n## Password Rotation\nCorporate passwords must be at least 16 characters and rotated using MFA.\n\n## Incident Reporting\nReport phishing emails to security@company.example within 1 hour.");

            var ingest = new IngestDocumentUseCase(
                repo,
                vectorStore,
                [new PlainTextAndMarkdownExtractor()],
                new SlidingWindowDocumentChunker(),
                embeddingService,
                new SystemDateTimeProvider());

            var ingestResult = await ingest.ExecuteAsync(
                new IngestDocumentCommand(tempFile, ["Employee"]),
                CancellationToken.None);

            Assert.Equal(2, ingestResult.ChunkCount);

            var ask = new AskQuestionUseCase(
                repo,
                vectorStore,
                embeddingService,
                chatService,
                userProvider);

            var answer = await ask.ExecuteAsync(
                new AskQuestionCommand("Where should I report phishing emails?"),
                CancellationToken.None);

            Assert.True(answer.HasGroundedSources);
            Assert.NotEmpty(answer.Citations);
            Assert.Contains("security@company.example", answer.Answer);
            Assert.Contains(answer.Citations, c => c.DocumentTitle == "IT Security Policy");
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task RuntimeAiHealthAndSettingsService_ChecksOllamaTags_AndPersistsSettings()
    {
        var tempSettings = Path.Combine(Path.GetTempPath(), $"eka_ai_settings_{Guid.NewGuid():N}.json");
        try
        {
            var handler = new StubHttpMessageHandler
            {
                OnSend = _ => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        """{"models":[{"name":"qwen3.5:4b"}]}""",
                        Encoding.UTF8,
                        "application/json")
                }
            };

            var factory = new SingleHttpClientFactory(new HttpClient(handler));
            var service = new RuntimeAiHealthAndSettingsService(
                Microsoft.Extensions.Options.Options.Create(new AiOptions { Provider = "Ollama", EmbeddingProvider = "LocalDeterministic", Endpoint = "http://localhost:11434", ChatModel = "qwen3.5:4b" }),
                factory,
                tempSettings);

            var ok = await service.CheckHealthAsync(CancellationToken.None);
            Assert.True(ok.IsHealthy);
            Assert.Equal("SYSTEM OK", ok.StatusLabel);

            await service.UpdateOllamaSettingsAsync("http://localhost:11434", "missing-model", CancellationToken.None);
            var missing = await service.CheckHealthAsync(CancellationToken.None);
            Assert.False(missing.IsHealthy);
            Assert.Equal("MODEL MISSING", missing.StatusLabel);
            Assert.True(File.Exists(tempSettings));
        }
        finally
        {
            if (File.Exists(tempSettings))
                File.Delete(tempSettings);
        }
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage>? OnSend { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(OnSend!(request));
    }

    private sealed class SingleHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }
}
