using PersonalRAGSystem.Application.Abstractions.VectorStore;
using PersonalRAGSystem.Application.Features.Chat.Dtos;
using PersonalRAGSystem.Application.Features.Evaluation;

namespace PersonalRAGSystem.Application.Tests;

public sealed class RetrievalEvaluationTests
{
    [Fact]
    public async Task EvaluateConfiguration_ComputesPrecisionRecallMrrHitRateAndRejectionRate()
    {
        var vectorStore = new InMemoryVectorStore();
        var docId = Guid.NewGuid();
        vectorStore.Records.AddRange(
        [
            new VectorRecord(Guid.NewGuid(), docId, "HR Policy", "Leave", 1, "Employees receive 12 casual leaves per year.", [1f, 0f, 0f]),
            new VectorRecord(Guid.NewGuid(), docId, "HR Policy", "Benefits", 2, "Health insurance covers dependents.", [0f, 1f, 0f])
        ]);

        var cases = new List<EvaluationCase>
        {
            new("How many casual leaves?", "HR Policy", "Leave", ["casual", "12"], "12 casual leaves per year", "HR Policy"),
            new("What is the Mars WiFi password?", IsUnanswerable: true)
        };

        var evaluator = new RetrievalEvaluator();
        var result = await evaluator.EvaluateConfigurationAsync(
            "Default",
            cases,
            vectorStore,
            new StubEmbeddingService(),
            [docId],
            new RetrievalOptions { TopK = 5, MinimumRelevanceThreshold = 0.20 },
            CancellationToken.None);

        Assert.Equal(1.0, result.Metrics.RecallAtK);
        Assert.Equal(1.0, result.Metrics.HitRateAtK);
        Assert.Equal(1.0, result.Metrics.MeanReciprocalRank);
        Assert.Equal(1.0, result.Metrics.UnanswerableRejectionRate);
        Assert.Equal(2, result.Metrics.TotalCases);
    }

    [Fact]
    public async Task CompareConfigurations_RanksBestThresholdFirst()
    {
        var vectorStore = new InMemoryVectorStore();
        var docId = Guid.NewGuid();
        vectorStore.Records.Add(
            new VectorRecord(Guid.NewGuid(), docId, "ML Guide", "Ch 1", 1, "Machine learning models learn from data.", [1f, 0f, 0f]));

        var cases = new List<EvaluationCase>
        {
            new("How do machine learning models learn?", "ML Guide", "Ch 1", ["learn", "data"]),
            new("Unrelated cafeteria WiFi password", IsUnanswerable: true)
        };

        var evaluator = new RetrievalEvaluator();
        var comparison = await evaluator.CompareConfigurationsAsync(
            cases,
            vectorStore,
            new StubEmbeddingService(),
            [docId],
            new Dictionary<string, RetrievalOptions>
            {
                ["TooPermissive"] = new() { MinimumRelevanceThreshold = 0.10 },
                ["Balanced"] = new() { MinimumRelevanceThreshold = 0.30 },
                ["TooStrict"] = new() { MinimumRelevanceThreshold = 0.95 }
            },
            CancellationToken.None);

        Assert.Equal(3, comparison.Count);
        Assert.Equal(0.0, comparison.First(c => c.ConfigurationName == "TooStrict").Metrics.HitRateAtK);
        Assert.Equal(1.0, comparison.First(c => c.ConfigurationName == "Balanced").Metrics.HitRateAtK);
    }

    [Fact]
    public void EvaluateAnswerAndCitations_SeparatesFaithfulnessFromCitationCorrectness()
    {
        var testCase = new EvaluationCase(
            "How many casual leaves?",
            ExpectedDocumentTitle: "HR Policy",
            ExpectedAnswer: "12 casual leaves annually",
            ExpectedCitation: "HR Policy");

        var response = new AskQuestionResponseDto(
            "Employees get 12 casual leaves annually.",
            HasGroundedSources: true,
            Citations: [new CitationDto(Guid.NewGuid(), "HR Policy", "Leave", 1, "12 casual leaves", 0.91)],
            ModelId: "test-model",
            PromptTokens: 100,
            CompletionTokens: 20);

        var eval = RetrievalEvaluator.EvaluateAnswerAndCitations(testCase, response);

        Assert.True(eval.AnswerFaithfulnessScore >= 0.75);
        Assert.Equal(1.0, eval.CitationCorrectnessScore);
        Assert.False(eval.CorrectlyRefusedUnanswerable);
    }
}
