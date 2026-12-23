using PersonalRAGSystem.Domain.ValueObjects;
using PersonalRAGSystem.Infrastructure.Ingestion;

namespace PersonalRAGSystem.Infrastructure.Tests;

public sealed class DocumentProcessingTests
{
    [Fact]
    public void NormalizePageText_RejoinsHyphenatedLineBreaks_AndCollapsesSpaces()
    {
        const string raw = "Without context, you will likely misin-\nterpret   results across   pages.\n\n\nNew paragraph.";
        var normalized = PdfTextExtractor.NormalizePageText(raw);

        Assert.Contains("misinterpret results across pages.", normalized);
        Assert.DoesNotContain("misin-\nterpret", normalized);
        Assert.Contains("\n\nNew paragraph.", normalized);
    }

    [Fact]
    public void DetectSectionHeading_ExtractsChapterOrNumberedHeading()
    {
        const string pageText = "CHAPTER 2 Applying Machine Learning\nAfter the data quality is good, understand context.";
        var heading = PdfTextExtractor.DetectSectionHeading(pageText);

        Assert.NotNull(heading);
        Assert.Contains("CHAPTER 2 Applying Machine Learning", heading);
    }

    [Fact]
    public void SlidingWindowDocumentChunker_PrefersParagraphAndSentenceBoundaries_AndPreservesMetadata()
    {
        var chunker = new SlidingWindowDocumentChunker();
        var docId = Guid.NewGuid();
        var paragraph1 = new string('a', 95) + ". First sentence ends cleanly.";
        var paragraph2 = new string('b', 95) + ". Second sentence ends cleanly.";
        var content = $"{paragraph1}\n\n{paragraph2}";

        var chunks = chunker.Chunk(
            docId,
            [new Application.Abstractions.Ingestion.ExtractedSegment("CHAPTER 1 Intro (p.8)", 8, content)],
            new ChunkingOptions(maxCharacters: 160, overlapCharacters: 20));

        Assert.True(chunks.Count >= 2);
        Assert.All(chunks, c =>
        {
            Assert.Equal("CHAPTER 1 Intro (p.8)", c.SectionReference);
            Assert.Equal(8, c.PageNumber);
        });
        Assert.EndsWith("cleanly.", chunks[0].Content);
    }
}
