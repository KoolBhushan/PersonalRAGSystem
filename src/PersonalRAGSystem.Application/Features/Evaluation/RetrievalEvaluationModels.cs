using PersonalRAGSystem.Application.Abstractions.VectorStore;

namespace PersonalRAGSystem.Application.Features.Evaluation;

public sealed record EvaluationCase(
    string Question,
    string? ExpectedDocumentTitle = null,
    string? ExpectedSectionReference = null,
    IReadOnlyList<string>? ExpectedKeywords = null,
    string? ExpectedAnswer = null,
    string? ExpectedCitation = null,
    bool IsUnanswerable = false);

public sealed record RelevanceDistribution(
    double Min,
    double Max,
    double Mean,
    double Median,
    int RelevantCount,
    int WeaklyRelevantCount,
    int InsufficientCount);

public sealed record RetrievalEvaluationMetrics(
    double PrecisionAtK,
    double RecallAtK,
    double MeanReciprocalRank,
    double HitRateAtK,
    double UnanswerableRejectionRate,
    RelevanceDistribution ScoreDistribution,
    int TotalCases,
    int AnswerableCases,
    int UnanswerableCases);

public sealed record RetrievalEvaluationConfigResult(
    string ConfigurationName,
    RetrievalOptions Options,
    RetrievalEvaluationMetrics Metrics);

public sealed record AnswerEvaluationResult(
    double AnswerFaithfulnessScore,
    double CitationCorrectnessScore,
    bool CorrectlyRefusedUnanswerable);
