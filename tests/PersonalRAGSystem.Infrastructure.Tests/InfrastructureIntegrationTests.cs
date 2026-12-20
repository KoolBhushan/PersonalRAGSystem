using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using PersonalRAGSystem.Application.Abstractions.Ingestion;
using PersonalRAGSystem.Application.Abstractions.VectorStore;
using PersonalRAGSystem.Domain.Entities;
using DomainDocumentFormat = PersonalRAGSystem.Domain.Enums.DocumentFormat;
using PersonalRAGSystem.Domain.ValueObjects;
using PersonalRAGSystem.Infrastructure.Ingestion;
using PersonalRAGSystem.Infrastructure.Persistence;
using PersonalRAGSystem.Infrastructure.Persistence.Repositories;
using PersonalRAGSystem.Infrastructure.VectorStore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace PersonalRAGSystem.Infrastructure.Tests;

public sealed class InfrastructureIntegrationTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly KnowledgeDbContext _dbContext;

    public InfrastructureIntegrationTests()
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
    public async Task SqliteRepositoryAndVectorStore_EnforcesAccessControl_AndRemovesStaleChunksOnReindex()
    {
        var repo = new SqliteDocumentRepository(_dbContext);
        var vectorStore = new SqliteHybridVectorStore(_dbContext);
        var now = DateTimeOffset.UtcNow;

        var hrDoc = KnowledgeDocument.Create(
            "HR Leave Policy",
            "leave.md",
            "C:\\docs\\leave.md",
            DomainDocumentFormat.Markdown,
            "hash-1",
            ["HR"],
            now);

        var oldChunk = DocumentChunk.Create(hrDoc.Id, 0, "Annual Leave", 1, "Employees receive 15 days of annual leave.");
        hrDoc.ReplaceChunks([oldChunk], "hash-1", now);

        await repo.AddAsync(hrDoc, CancellationToken.None);
        await vectorStore.ReplaceDocumentVectorsAsync(
            hrDoc.Id,
            [new VectorRecord(oldChunk.Id, hrDoc.Id, hrDoc.Title, oldChunk.SectionReference, oldChunk.PageNumber, oldChunk.Content, [1f, 0f, 0f])],
            CancellationToken.None);

        // Unauthorized user has no authorized document IDs
        var unauthorizedUser = new UserContext("u1", "Bob", ["Engineering"]);
        var unauthorizedIds = await repo.GetAuthorizedDocumentIdsAsync(unauthorizedUser, CancellationToken.None);
        Assert.Empty(unauthorizedIds);

        // Authorized user gets the document ID and matches vector search
        var hrUser = new UserContext("u2", "Alice", ["HR"]);
        var authorizedIds = await repo.GetAuthorizedDocumentIdsAsync(hrUser, CancellationToken.None);
        var singleId = Assert.Single(authorizedIds);
        Assert.Equal(hrDoc.Id, singleId);

        var hits = await vectorStore.SearchAsync("annual leave", [1f, 0f, 0f], authorizedIds, 5, 0.2, CancellationToken.None);
        Assert.Single(hits);
        Assert.Contains("15 days", hits[0].Content);

        // Re-index with new content; stale chunk must disappear from both DB and vector store
        var loaded = await repo.GetByIdAsync(hrDoc.Id, CancellationToken.None);
        Assert.NotNull(loaded);

        var newChunk = DocumentChunk.Create(loaded.Id, 0, "Annual Leave", 1, "Employees receive 22 days of annual leave.");
        loaded.ReplaceChunks([newChunk], "hash-2", now.AddMinutes(10));
        await repo.UpdateAsync(loaded, CancellationToken.None);
        await vectorStore.ReplaceDocumentVectorsAsync(
            loaded.Id,
            [new VectorRecord(newChunk.Id, loaded.Id, loaded.Title, newChunk.SectionReference, newChunk.PageNumber, newChunk.Content, [1f, 0f, 0f])],
            CancellationToken.None);

        Assert.Equal(1, await _dbContext.Chunks.CountAsync());
        Assert.Equal(1, await _dbContext.VectorEntries.CountAsync());

        var updatedHits = await vectorStore.SearchAsync("annual leave", [1f, 0f, 0f], authorizedIds, 5, 0.2, CancellationToken.None);
        var hit = Assert.Single(updatedHits);
        Assert.Contains("22 days", hit.Content);
        Assert.DoesNotContain("15 days", hit.Content);
    }

    [Fact]
    public async Task PlainTextAndMarkdownExtractor_ExtractsHeadingSections()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"eka_test_{Guid.NewGuid():N}.md");
        try
        {
            await File.WriteAllTextAsync(tempFile, "# Onboarding Guide\n\n## VPN Access\nInstall the WireGuard client.\n\n## Badges\nPick up badges at reception.");

            var extractor = new PlainTextAndMarkdownExtractor();
            Assert.True(extractor.CanExtract(tempFile));

            var extracted = await extractor.ExtractAsync(tempFile, CancellationToken.None);
            Assert.Equal("Onboarding Guide", extracted.Title);
            Assert.Equal(DomainDocumentFormat.Markdown, extracted.Format);
            Assert.Equal(2, extracted.Segments.Count);
            Assert.Equal("VPN Access", extracted.Segments[0].SectionReference);
            Assert.Contains("WireGuard", extracted.Segments[0].Text);
            Assert.Equal("Badges", extracted.Segments[1].SectionReference);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task DocxTextExtractor_ExtractsHeadingAndBodyParagraphs()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"eka_test_{Guid.NewGuid():N}.docx");
        try
        {
            using (var wordDoc = WordprocessingDocument.Create(tempFile, WordprocessingDocumentType.Document))
            {
                var mainPart = wordDoc.AddMainDocumentPart();
                mainPart.Document = new Document(
                    new Body(
                        new Paragraph(
                            new ParagraphProperties(new ParagraphStyleId { Val = "Heading1" }),
                            new Run(new Text("Security Policy"))),
                        new Paragraph(
                            new Run(new Text("All laptops must use full-disk encryption.")))));
                mainPart.Document.Save();
            }

            var extractor = new DocxTextExtractor();
            Assert.True(extractor.CanExtract(tempFile));

            var extracted = await extractor.ExtractAsync(tempFile, CancellationToken.None);
            Assert.Equal(DomainDocumentFormat.Docx, extracted.Format);
            var segment = Assert.Single(extracted.Segments);
            Assert.Equal("Security Policy", segment.SectionReference);
            Assert.Contains("full-disk encryption", segment.Text);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public void SlidingWindowDocumentChunker_SplitsLongTextWithOverlapAndPreservesMetadata()
    {
        var chunker = new SlidingWindowDocumentChunker();
        var docId = Guid.NewGuid();
        var longText = string.Join(" ", Enumerable.Repeat("Enterprise RAG architecture preserves citations.", 15));
        var segments = new[] { new ExtractedSegment("Architecture", 3, longText) };

        var chunks = chunker.Chunk(docId, segments, new ChunkingOptions(maxCharacters: 200, overlapCharacters: 40));

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, c =>
        {
            Assert.Equal("Architecture", c.SectionReference);
            Assert.Equal(3, c.PageNumber);
            Assert.True(c.Content.Length <= 200);
        });
    }

    [Fact]
    public async Task JsonTextExtractor_ExtractsTopLevelSectionsAndNestedValues()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"eka_test_{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(
                tempFile,
                """
                {
                  "vpnPolicy": {
                    "protocol": "WireGuard",
                    "mfaRequired": true
                  },
                  "supportHours": "24/7"
                }
                """);

            var extractor = new JsonTextExtractor();
            Assert.True(extractor.CanExtract(tempFile));

            var extracted = await extractor.ExtractAsync(tempFile, CancellationToken.None);
            Assert.Equal(DomainDocumentFormat.Json, extracted.Format);
            Assert.Equal(2, extracted.Segments.Count);
            Assert.Equal("vpnPolicy", extracted.Segments[0].SectionReference);
            Assert.Contains("WireGuard", extracted.Segments[0].Text);
            Assert.Equal("supportHours", extracted.Segments[1].SectionReference);
            Assert.Contains("24/7", extracted.Segments[1].Text);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public void ResolveCrossPlatformSqliteConnectionString_ResolvesRelativePathToLocalAppData_AndPreservesMemoryAndRooted()
    {
        var memory = DependencyInjection.ResolveCrossPlatformSqliteConnectionString("Data Source=:memory:");
        Assert.Contains(":memory:", memory, StringComparison.OrdinalIgnoreCase);

        var rootedPath = Path.Combine(Path.GetTempPath(), "custom.db");
        var rooted = DependencyInjection.ResolveCrossPlatformSqliteConnectionString($"Data Source={rootedPath}");
        Assert.Contains(rootedPath, rooted, StringComparison.OrdinalIgnoreCase);

        var relative = DependencyInjection.ResolveCrossPlatformSqliteConnectionString("Data Source=knowledge_assistant.db");
        Assert.Contains("PersonalRAGSystem", relative, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("knowledge_assistant.db", relative, StringComparison.OrdinalIgnoreCase);
    }
}
