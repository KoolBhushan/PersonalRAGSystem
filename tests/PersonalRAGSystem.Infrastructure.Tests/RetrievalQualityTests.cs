using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PersonalRAGSystem.Application.Abstractions.VectorStore;
using PersonalRAGSystem.Infrastructure.Persistence;
using PersonalRAGSystem.Infrastructure.VectorStore;

namespace PersonalRAGSystem.Infrastructure.Tests;

public sealed class RetrievalQualityTests
{
    [Fact]
    public async Task SearchAsync_AppliesMetadataFilter_ExactPhraseBoost_AndDuplicateDeduplication()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"rag_ret_quality_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "ret_quality.db");

        try
        {
            var options = new DbContextOptionsBuilder<KnowledgeDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;

            await using var dbContext = new KnowledgeDbContext(options);
            await dbContext.Database.EnsureCreatedAsync();

            var vectorStore = new SqliteHybridVectorStore(dbContext);
            var docId = Guid.NewGuid();
            var vec = new[] { 0.8f, 0.2f, 0.0f };

            await vectorStore.ReplaceDocumentVectorsAsync(
                docId,
                [
                    new VectorRecord(Guid.NewGuid(), docId, "HR Handbook", "Leave Policy", 2, "Annual casual leave entitlement is twelve days per calendar year.", vec),
                    new VectorRecord(Guid.NewGuid(), docId, "HR Handbook", "Leave Policy", 3, "Annual casual leave entitlement is twelve days per calendar year.", vec),
                    new VectorRecord(Guid.NewGuid(), docId, "HR Handbook", "Travel Policy", 8, "Business travel expenses require receipts.", [0.1f, 0.9f, 0.0f])
                ],
                CancellationToken.None);

            var results = await vectorStore.SearchAsync(
                "casual leave entitlement",
                vec,
                [docId],
                new RetrievalOptions
                {
                    VectorWeight = 0.40,
                    KeywordWeight = 0.60,
                    ExactPhraseBoost = 0.15,
                    MinimumRelevanceThreshold = 0.15,
                    TopK = 5,
                    DeduplicateNearDuplicates = true,
                    DuplicateSimilarityThreshold = 0.85
                },
                expectedEmbeddingConfigKey: null,
                metadataFilter: new RetrievalMetadataFilter(DocumentTitleContains: "HR Handbook", SectionContains: "Leave"),
                CancellationToken.None);

            // Near-duplicate chunk on page 3 should be deduplicated, and Travel Policy filtered out by SectionContains
            var single = Assert.Single(results);
            Assert.Equal("Leave Policy", single.SectionReference);
            Assert.Equal(2, single.PageNumber);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void RetrievalOptions_ClassifiesRelevantWeaklyRelevantAndInsufficientTiers()
    {
        var opts = new RetrievalOptions
        {
            MinimumRelevanceThreshold = 0.25,
            StrongRelevanceThreshold = 0.50
        };

        Assert.Equal(RelevanceTier.Insufficient, opts.Classify(0.22));
        Assert.Equal(RelevanceTier.WeaklyRelevant, opts.Classify(0.35));
        Assert.Equal(RelevanceTier.Relevant, opts.Classify(0.66));
    }
}
