using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PersonalRAGSystem.Application.Features.Chat.Commands;
using PersonalRAGSystem.Application.Features.Documents.Commands;
using PersonalRAGSystem.Domain.ValueObjects;
using PersonalRAGSystem.Infrastructure.AI;
using PersonalRAGSystem.Infrastructure.Ingestion;
using PersonalRAGSystem.Infrastructure.Persistence;
using PersonalRAGSystem.Infrastructure.Persistence.Repositories;
using PersonalRAGSystem.Infrastructure.Security;
using PersonalRAGSystem.Infrastructure.Time;
using PersonalRAGSystem.Infrastructure.VectorStore;
using Microsoft.Extensions.AI;

namespace PersonalRAGSystem.Infrastructure.Tests;

public sealed class AuthorizationTests
{
    [Fact]
    public async Task FilterAuthorizedDocumentIdsAsync_RevalidatesPermissions_WhenUserRoleChangesBetweenTurns()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"rag_auth_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "auth.db");
        var hrFile = Path.Combine(tempDir, "hr-salaries.md");
        var pubFile = Path.Combine(tempDir, "welcome.md");
        await File.WriteAllTextAsync(hrFile, "# HR\n\nConfidential HR salary bands.");
        await File.WriteAllTextAsync(pubFile, "# Welcome\n\nGeneral onboarding guide.");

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
            var embedder = new MeaiEmbeddingService(new DeterministicEmbeddingGenerator(), NullLogger<MeaiEmbeddingService>.Instance);

            var ingest = new IngestDocumentUseCase(
                repo,
                vectorStore,
                [new PlainTextAndMarkdownExtractor()],
                new SlidingWindowDocumentChunker(),
                embedder,
                new SystemDateTimeProvider(),
                uow);

            var hrDoc = await ingest.ExecuteAsync(new IngestDocumentCommand(hrFile, ["HR"]), CancellationToken.None);
            var pubDoc = await ingest.ExecuteAsync(new IngestDocumentCommand(pubFile, []), CancellationToken.None);

            var userContext = new InMemoryUserContextProvider();
            var authService = new DocumentAuthorizationService(userContext, repo, NullLogger<DocumentAuthorizationService>.Instance);

            userContext.SetCurrentUser(new UserContext("hr-1", "HR Admin", ["HR"]));
            var hrAllowed = await authService.FilterAuthorizedDocumentIdsAsync([hrDoc.DocumentId, pubDoc.DocumentId], CancellationToken.None);
            Assert.Equal(2, hrAllowed.Count);

            userContext.SetCurrentUser(new UserContext("student-1", "Student", ["Student"]));
            var studentAllowed = await authService.FilterAuthorizedDocumentIdsAsync([hrDoc.DocumentId, pubDoc.DocumentId], CancellationToken.None);
            var single = Assert.Single(studentAllowed);
            Assert.Equal(pubDoc.DocumentId, single);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task AskQuestionUseCase_WithAuthorizationService_RejectsUnauthorizedRoleBeforeSearchOrLlm()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"rag_auth_ask_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "auth_ask.db");
        var finFile = Path.Combine(tempDir, "finance.md");
        await File.WriteAllTextAsync(finFile, "# Finance\n\nConfidential Q4 revenue numbers.");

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
            var embedder = new MeaiEmbeddingService(new DeterministicEmbeddingGenerator(), NullLogger<MeaiEmbeddingService>.Instance);
            var chat = new MeaiChatCompletionService(new DeterministicGroundedChatClient(), NullLogger<MeaiChatCompletionService>.Instance);

            var ingest = new IngestDocumentUseCase(
                repo,
                vectorStore,
                [new PlainTextAndMarkdownExtractor()],
                new SlidingWindowDocumentChunker(),
                embedder,
                new SystemDateTimeProvider(),
                uow);

            await ingest.ExecuteAsync(new IngestDocumentCommand(finFile, ["Finance"]), CancellationToken.None);

            var userContext = new InMemoryUserContextProvider();
            userContext.SetCurrentUser(new UserContext("guest-1", "Guest", ["Guest"]));
            var authService = new DocumentAuthorizationService(userContext, repo, NullLogger<DocumentAuthorizationService>.Instance);

            var ask = new AskQuestionUseCase(repo, vectorStore, embedder, chat, userContext, authService);
            var response = await ask.ExecuteAsync(new AskQuestionCommand("What is Q4 revenue?"), CancellationToken.None);

            Assert.False(response.HasGroundedSources);
            Assert.Empty(response.Citations);
            Assert.Equal("none", response.ModelId);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
