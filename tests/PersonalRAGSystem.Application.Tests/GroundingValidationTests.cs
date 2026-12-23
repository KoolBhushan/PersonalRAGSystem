using PersonalRAGSystem.Application.Abstractions.AI;
using PersonalRAGSystem.Application.Features.Chat.Validation;

namespace PersonalRAGSystem.Application.Tests;

public sealed class GroundingValidationTests
{
    private readonly GroundingValidator _validator = new();

    [Fact]
    public void Validate_StripsCitationsAndMarksInsufficient_WhenAnswerIsRefusal()
    {
        var chunkId = Guid.NewGuid();
        var context = new[]
        {
            new GroundedContextItem(Guid.NewGuid(), "ML Guide", "Page 2", 2, "Copyright notice and distribution terms.", 0.22, chunkId)
        };

        var result = _validator.Validate(
            "What is the Mars cafeteria WiFi password?",
            "I do not know based on the provided documents.",
            context);

        Assert.Equal(GroundingStatus.InsufficientEvidence, result.Status);
        Assert.False(result.IsSupported);
        Assert.Empty(result.SupportingChunkIds);
    }

    [Fact]
    public void Validate_RejectsUnsupportedFabricatedNumbers_NotInRetrievedContext()
    {
        var chunkId = Guid.NewGuid();
        var context = new[]
        {
            new GroundedContextItem(Guid.NewGuid(), "HR Policy", "Leave", 3, "Employees receive 12 casual leaves per calendar year.", 0.88, chunkId)
        };

        var result = _validator.Validate(
            "How many casual leaves do employees receive?",
            "Employees receive 45 casual leaves per year and a 5000 bonus.",
            context);

        Assert.Equal(GroundingStatus.Unsupported, result.Status);
        Assert.False(result.IsSupported);
        Assert.Empty(result.SupportingChunkIds);
        Assert.Contains("do not know", result.ValidatedAnswer, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Validate_DetectsConflictingEvidenceAcrossChunks_AndSurfacesConflictNote()
    {
        var c1 = Guid.NewGuid();
        var c2 = Guid.NewGuid();
        var context = new[]
        {
            new GroundedContextItem(Guid.NewGuid(), "HR Policy 2024", "Leave", 1, "Employees receive 12 casual leaves per year.", 0.85, c1),
            new GroundedContextItem(Guid.NewGuid(), "HR Policy 2026", "Leave", 2, "Employees receive 15 casual leaves per year.", 0.82, c2)
        };

        var result = _validator.Validate(
            "How many casual leaves do employees receive?",
            "The retrieved policy mentions 12 casual leaves per year.",
            context);

        Assert.Equal(GroundingStatus.ConflictingEvidence, result.Status);
        Assert.True(result.IsSupported);
        Assert.True(result.HasConflictingEvidence);
        Assert.NotNull(result.ConflictSummary);
        Assert.Contains("Note:", result.ValidatedAnswer);
    }

    [Fact]
    public void Validate_AssociatesCitationsOnlyWithSupportingChunks()
    {
        var supportingChunk = Guid.NewGuid();
        var unrelatedChunk = Guid.NewGuid();
        var context = new[]
        {
            new GroundedContextItem(Guid.NewGuid(), "HR Policy", "Sick Leave", 4, "Sick leave allowance is 10 paid days annually.", 0.90, supportingChunk),
            new GroundedContextItem(Guid.NewGuid(), "Travel Guide", "Flights", 9, "Economy class is standard for domestic flights.", 0.30, unrelatedChunk)
        };

        var result = _validator.Validate(
            "How many sick leave days are allowed?",
            "The sick leave allowance is 10 paid days annually.",
            context);

        Assert.Equal(GroundingStatus.Grounded, result.Status);
        Assert.True(result.IsSupported);
        var single = Assert.Single(result.SupportingChunkIds);
        Assert.Equal(supportingChunk, single);
    }
}
