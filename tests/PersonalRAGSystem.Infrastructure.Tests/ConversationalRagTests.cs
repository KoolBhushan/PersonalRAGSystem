using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PersonalRAGSystem.Application.Features.Chat.Commands;
using PersonalRAGSystem.Application.Features.Chat.QueryRewriting;
using PersonalRAGSystem.Application.Features.Chat.Validation;
using PersonalRAGSystem.Application.Features.Documents.Commands;
using PersonalRAGSystem.Domain.ValueObjects;
using PersonalRAGSystem.Infrastructure.AI;
using PersonalRAGSystem.Infrastructure.Ingestion;
using PersonalRAGSystem.Infrastructure.Persistence;
using PersonalRAGSystem.Infrastructure.Persistence.Repositories;
using PersonalRAGSystem.Infrastructure.Security;
using PersonalRAGSystem.Infrastructure.Time;
using PersonalRAGSystem.Infrastructure.VectorStore;

namespace PersonalRAGSystem.Infrastructure.Tests;

public sealed class ConversationalRagTests
{
    [Fact]
    public async Task AskQuestionUseCase_PersistsConversation_RewritesFollowUp_AndHandlesTopicSwitch()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"rag_conv_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "conv.db");
        var policyFile = Path.Combine(tempDir, "leave-policy.md");
        await File.WriteAllTextAsync(
            policyFile,
            "# Leave Policy\n\nEmployees receive 12 casual leaves annually.\n\nSick leave entitlement is 10 paid days per year.\n\n# Travel Policy\n\nDomestic travel uses economy class.");

        try
        {
            var options = new DbContextOptionsBuilder<KnowledgeDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;

            await using var dbContext = new KnowledgeDbContext(options);
            await dbContext.Database.EnsureCreatedAsync();

            var docRepo = new SqliteDocumentRepository(dbContext);
            var convRepo = new SqliteConversationRepository(dbContext);
            var vectorStore = new SqliteHybridVectorStore(dbContext);
            var uow = new SqliteUnitOfWork(dbContext);
            var embedder = new MeaiEmbeddingService(new DeterministicEmbeddingGenerator(), NullLogger<MeaiEmbeddingService>.Instance);
            var chat = new MeaiChatCompletionService(new DeterministicGroundedChatClient(), NullLogger<MeaiChatCompletionService>.Instance);
            var userContext = new InMemoryUserContextProvider();
            userContext.SetCurrentUser(new UserContext("emp-1", "Employee", ["Employee"]));
            var auth = new DocumentAuthorizationService(userContext, docRepo, NullLogger<DocumentAuthorizationService>.Instance);
            var clock = new SystemDateTimeProvider();

            var ingest = new IngestDocumentUseCase(
                docRepo,
                vectorStore,
                [new PlainTextAndMarkdownExtractor()],
                new SlidingWindowDocumentChunker(),
                embedder,
                clock,
                uow);

            await ingest.ExecuteAsync(new IngestDocumentCommand(policyFile, ["Employee"]), CancellationToken.None);

            var ask = new AskQuestionUseCase(
                docRepo,
                vectorStore,
                embedder,
                chat,
                userContext,
                auth,
                new GroundingValidator(),
                convRepo,
                new ContextualQueryRewriter(),
                clock);

            // Turn 1: initial question
            var turn1 = await ask.ExecuteAsync(
                new AskQuestionCommand("How many casual leaves are available in the leave policy?"),
                CancellationToken.None);

            Assert.NotNull(turn1.ConversationId);
            Assert.False(turn1.WasQueryRewritten);
            Assert.True(turn1.HasGroundedSources);

            // Turn 2: follow-up question
            var turn2 = await ask.ExecuteAsync(
                new AskQuestionCommand("What about sick leave?", ConversationId: turn1.ConversationId),
                CancellationToken.None);

            Assert.Equal(turn1.ConversationId, turn2.ConversationId);
            Assert.True(turn2.WasQueryRewritten);
            Assert.Contains("casual leaves", turn2.RewrittenQuery, StringComparison.OrdinalIgnoreCase);
            Assert.True(turn2.HasGroundedSources);

            // Turn 3: unrelated standalone topic change -> should NOT rewrite with leave context
            var turn3 = await ask.ExecuteAsync(
                new AskQuestionCommand("What class is used for domestic travel?", ConversationId: turn1.ConversationId),
                CancellationToken.None);

            Assert.False(turn3.WasQueryRewritten);
            Assert.Null(turn3.RewrittenQuery);

            var savedConv = await convRepo.GetByIdAsync(turn1.ConversationId!.Value, "emp-1", CancellationToken.None);
            Assert.NotNull(savedConv);
            Assert.Equal(6, savedConv.Messages.Count);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task AskQuestionUseCase_EnforcesAccessControl_OnConversationFollowUps()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"rag_conv_rbac_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "conv_rbac.db");
        var hrFile = Path.Combine(tempDir, "hr-only.md");
        await File.WriteAllTextAsync(hrFile, "# HR Confidential\n\nCasual leave policy grants 12 days.");

        try
        {
            var options = new DbContextOptionsBuilder<KnowledgeDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;

            await using var dbContext = new KnowledgeDbContext(options);
            await dbContext.Database.EnsureCreatedAsync();

            var docRepo = new SqliteDocumentRepository(dbContext);
            var convRepo = new SqliteConversationRepository(dbContext);
            var vectorStore = new SqliteHybridVectorStore(dbContext);
            var uow = new SqliteUnitOfWork(dbContext);
            var embedder = new MeaiEmbeddingService(new DeterministicEmbeddingGenerator(), NullLogger<MeaiEmbeddingService>.Instance);
            var chat = new MeaiChatCompletionService(new DeterministicGroundedChatClient(), NullLogger<MeaiChatCompletionService>.Instance);
            var userContext = new InMemoryUserContextProvider();
            var auth = new DocumentAuthorizationService(userContext, docRepo, NullLogger<DocumentAuthorizationService>.Instance);
            var clock = new SystemDateTimeProvider();

            var ingest = new IngestDocumentUseCase(
                docRepo,
                vectorStore,
                [new PlainTextAndMarkdownExtractor()],
                new SlidingWindowDocumentChunker(),
                embedder,
                clock,
                uow);

            await ingest.ExecuteAsync(new IngestDocumentCommand(hrFile, ["HR"]), CancellationToken.None);

            var ask = new AskQuestionUseCase(
                docRepo,
                vectorStore,
                embedder,
                chat,
                userContext,
                auth,
                new GroundingValidator(),
                convRepo,
                new ContextualQueryRewriter(),
                clock);

            userContext.SetCurrentUser(new UserContext("user-1", "HR User", ["HR"]));
            var turn1 = await ask.ExecuteAsync(new AskQuestionCommand("What is the casual leave policy?"), CancellationToken.None);
            Assert.True(turn1.HasGroundedSources);

            // Revoke HR role before follow-up
            userContext.SetCurrentUser(new UserContext("user-1", "Guest User", ["Guest"]));
            var turn2 = await ask.ExecuteAsync(
                new AskQuestionCommand("What about sick leave?", ConversationId: turn1.ConversationId),
                CancellationToken.None);

            Assert.False(turn2.HasGroundedSources);
            Assert.Empty(turn2.Citations);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
