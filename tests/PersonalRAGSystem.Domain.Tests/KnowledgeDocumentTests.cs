using PersonalRAGSystem.Domain.Entities;
using PersonalRAGSystem.Domain.Enums;
using PersonalRAGSystem.Domain.Exceptions;
using PersonalRAGSystem.Domain.ValueObjects;

namespace PersonalRAGSystem.Domain.Tests;

public sealed class KnowledgeDocumentTests
{
    [Fact]
    public void Create_WithEmptyTitle_ThrowsDomainException()
    {
        var act = () => KnowledgeDocument.Create(
            " ",
            "sop.md",
            "C:\\docs\\sop.md",
            DocumentFormat.Markdown,
            "hash1",
            null,
            DateTimeOffset.UtcNow);

        Assert.Throws<DomainException>(act);
    }

    [Fact]
    public void ReplaceChunks_ReplacesPreviousChunksAndMarksIndexed()
    {
        var now = DateTimeOffset.UtcNow;
        var doc = KnowledgeDocument.Create(
            "HR Policy",
            "hr.md",
            "C:\\docs\\hr.md",
            DocumentFormat.Markdown,
            "hash1",
            ["HR"],
            now);

        var firstChunk = DocumentChunk.Create(doc.Id, 0, "Section 1", 1, "Old content");
        doc.ReplaceChunks([firstChunk], "hash1", now);

        var replacementChunk = DocumentChunk.Create(doc.Id, 0, "Section 2", 2, "Updated content");
        doc.ReplaceChunks([replacementChunk], "hash2", now.AddMinutes(5));

        Assert.Equal(DocumentStatus.Indexed, doc.Status);
        Assert.Equal("hash2", doc.ContentHash);
        var single = Assert.Single(doc.Chunks);
        Assert.Equal("Updated content", single.Content);
        Assert.Equal("Section 2", single.SectionReference);
    }

    [Fact]
    public void CanBeAccessedBy_EnforcesAllowedRoles_AndAllowsPublicWhenEmpty()
    {
        var restrictedDoc = KnowledgeDocument.Create(
            "Finance SOP",
            "finance.pdf",
            "C:\\docs\\finance.pdf",
            DocumentFormat.Pdf,
            "h1",
            ["Finance", "Admin"],
            DateTimeOffset.UtcNow);

        var publicDoc = KnowledgeDocument.Create(
            "General Handbook",
            "handbook.md",
            "C:\\docs\\handbook.md",
            DocumentFormat.Markdown,
            "h2",
            [],
            DateTimeOffset.UtcNow);

        var engineer = new UserContext("u1", "Alice", ["Engineering"]);
        var financeUser = new UserContext("u2", "Bob", ["finance"]);

        Assert.False(restrictedDoc.CanBeAccessedBy(engineer));
        Assert.True(restrictedDoc.CanBeAccessedBy(financeUser));
        Assert.True(publicDoc.CanBeAccessedBy(engineer));
    }

    [Fact]
    public void ChunkingOptions_InvalidOverlap_ThrowsDomainException()
    {
        Assert.Throws<DomainException>(() => new ChunkingOptions(maxCharacters: 200, overlapCharacters: 200));
        Assert.Throws<DomainException>(() => new ChunkingOptions(maxCharacters: 50, overlapCharacters: 10));
    }
}
