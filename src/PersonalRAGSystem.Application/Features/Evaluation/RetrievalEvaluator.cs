using PersonalRAGSystem.Application.Abstractions.AI;
using PersonalRAGSystem.Application.Abstractions.VectorStore;
using PersonalRAGSystem.Application.Features.Chat.Dtos;

namespace PersonalRAGSystem.Application.Features.Evaluation;

/// <summary>
/// Evaluates hybrid retrieval configurations using Precision@K, Recall@K, MRR, HitRate@K,
/// unanswerable rejection rate, and answer/citation faithfulness.
/// </summary>
public sealed class RetrievalEvaluator
{
    public async Task<RetrievalEvaluationConfigResult> EvaluateConfigurationAsync(
        string configurationName,
        IReadOnlyList<EvaluationCase> cases,
        IVectorStore vectorStore,
        IEmbeddingService embeddingService,
        IReadOnlyCollection<Guid> allowedDocumentIds,
        RetrievalOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cases);
        ArgumentNullException.ThrowIfNull(vectorStore);
        ArgumentNullException.ThrowIfNull(embeddingService);
        ArgumentNullException.ThrowIfNull(allowedDocumentIds);
        ArgumentNullException.ThrowIfNull(options);

        var activeEmbed = embeddingService.GetActiveModelDescriptor();
        var topK = Math.Clamp(options.TopK, 1, 20);

        double precisionSum = 0;
        double recallSum = 0;
        double mrrSum = 0;
        int hits = 0;
        int answerableCount = 0;
        int unanswerableCount = 0;
        int unanswerableRejected = 0;

        var topScores = new List<double>();
        int relevantCount = 0;
        int weaklyRelevantCount = 0;
        int insufficientCount = 0;

        foreach (var item in cases)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var queryEmbedding = await embeddingService.GenerateEmbeddingAsync(item.Question, cancellationToken);
            var results = await vectorStore.SearchAsync(
                item.Question,
                queryEmbedding,
                allowedDocumentIds,
                options,
                activeEmbed.ConfigKey,
                metadataFilter: null,
                cancellationToken);

            var topScore = results.Count > 0 ? results[0].Score : 0.0;
            topScores.Add(topScore);

            switch (options.Classify(topScore))
            {
                case RelevanceTier.Relevant:
                    relevantCount++;
                    break;
                case RelevanceTier.WeaklyRelevant:
                    weaklyRelevantCount++;
                    break;
                default:
                    insufficientCount++;
                    break;
            }

            if (item.IsUnanswerable)
            {
                unanswerableCount++;
                if (results.Count == 0)
                    unanswerableRejected++;
                continue;
            }

            answerableCount++;
            var relevantMatches = 0;
            var firstRelevantRank = 0;

            for (var i = 0; i < results.Count; i++)
            {
                if (IsRelevantMatch(item, results[i]))
                {
                    relevantMatches++;
                    if (firstRelevantRank == 0)
                        firstRelevantRank = i + 1;
                }
            }

            if (results.Count > 0)
                precisionSum += (double)relevantMatches / Math.Min(topK, results.Count);

            // Recall@K against expected match presence (1 expected relevant target unit per test case)
            if (relevantMatches > 0)
            {
                recallSum += 1.0;
                hits++;
                mrrSum += 1.0 / firstRelevantRank;
            }
        }

        var distribution = BuildDistribution(topScores, relevantCount, weaklyRelevantCount, insufficientCount);

        var metrics = new RetrievalEvaluationMetrics(
            PrecisionAtK: answerableCount > 0 ? Math.Round(precisionSum / answerableCount, 4) : 0,
            RecallAtK: answerableCount > 0 ? Math.Round(recallSum / answerableCount, 4) : 0,
            MeanReciprocalRank: answerableCount > 0 ? Math.Round(mrrSum / answerableCount, 4) : 0,
            HitRateAtK: answerableCount > 0 ? Math.Round((double)hits / answerableCount, 4) : 0,
            UnanswerableRejectionRate: unanswerableCount > 0 ? Math.Round((double)unanswerableRejected / unanswerableCount, 4) : 1.0,
            ScoreDistribution: distribution,
            TotalCases: cases.Count,
            AnswerableCases: answerableCount,
            UnanswerableCases: unanswerableCount);

        return new RetrievalEvaluationConfigResult(configurationName, options, metrics);
    }

    public async Task<IReadOnlyList<RetrievalEvaluationConfigResult>> CompareConfigurationsAsync(
        IReadOnlyList<EvaluationCase> cases,
        IVectorStore vectorStore,
        IEmbeddingService embeddingService,
        IReadOnlyCollection<Guid> allowedDocumentIds,
        IReadOnlyDictionary<string, RetrievalOptions> candidates,
        CancellationToken cancellationToken)
    {
        var results = new List<RetrievalEvaluationConfigResult>(candidates.Count);
        foreach (var (name, options) in candidates)
        {
            results.Add(await EvaluateConfigurationAsync(
                name,
                cases,
                vectorStore,
                embeddingService,
                allowedDocumentIds,
                options,
                cancellationToken));
        }

        return results
            .OrderByDescending(r => r.Metrics.MeanReciprocalRank + r.Metrics.UnanswerableRejectionRate)
            .ThenByDescending(r => r.Metrics.PrecisionAtK)
            .ToArray();
    }

    public static AnswerEvaluationResult EvaluateAnswerAndCitations(
        EvaluationCase testCase,
        AskQuestionResponseDto response)
    {
        ArgumentNullException.ThrowIfNull(testCase);
        ArgumentNullException.ThrowIfNull(response);

        if (testCase.IsUnanswerable)
        {
            var refused = !response.HasGroundedSources ||
                          response.Answer.Contains("do not know", StringComparison.OrdinalIgnoreCase);
            return new AnswerEvaluationResult(
                AnswerFaithfulnessScore: refused ? 1.0 : 0.0,
                CitationCorrectnessScore: refused && response.Citations.Count == 0 ? 1.0 : 0.0,
                CorrectlyRefusedUnanswerable: refused);
        }

        double faithfulness = 0.0;
        if (!string.IsNullOrWhiteSpace(testCase.ExpectedAnswer))
        {
            var expectedTerms = TokenizeSimple(testCase.ExpectedAnswer);
            var actualTerms = TokenizeSimple(response.Answer);
            if (expectedTerms.Count > 0)
            {
                faithfulness = (double)expectedTerms.Count(actualTerms.Contains) / expectedTerms.Count;
            }
        }
        else if (testCase.ExpectedKeywords is { Count: > 0 })
        {
            var matched = testCase.ExpectedKeywords.Count(k =>
                response.Answer.Contains(k, StringComparison.OrdinalIgnoreCase));
            faithfulness = (double)matched / testCase.ExpectedKeywords.Count;
        }

        double citationCorrectness = 0.0;
        if (response.Citations.Count > 0)
        {
            if (!string.IsNullOrWhiteSpace(testCase.ExpectedCitation))
            {
                citationCorrectness = response.Citations.Any(c =>
                    c.DocumentTitle.Contains(testCase.ExpectedCitation, StringComparison.OrdinalIgnoreCase) ||
                    c.SectionReference.Contains(testCase.ExpectedCitation, StringComparison.OrdinalIgnoreCase))
                    ? 1.0
                    : 0.0;
            }
            else if (!string.IsNullOrWhiteSpace(testCase.ExpectedDocumentTitle))
            {
                citationCorrectness = response.Citations.Any(c =>
                    c.DocumentTitle.Contains(testCase.ExpectedDocumentTitle, StringComparison.OrdinalIgnoreCase))
                    ? 1.0
                    : 0.0;
            }
            else
            {
                citationCorrectness = 1.0;
            }
        }

        return new AnswerEvaluationResult(
            Math.Round(faithfulness, 4),
            Math.Round(citationCorrectness, 4),
            CorrectlyRefusedUnanswerable: false);
    }

    private static bool IsRelevantMatch(EvaluationCase item, VectorSearchResult result)
    {
        var docMatch = string.IsNullOrWhiteSpace(item.ExpectedDocumentTitle) ||
                       result.DocumentTitle.Contains(item.ExpectedDocumentTitle, StringComparison.OrdinalIgnoreCase);

        var sectionMatch = string.IsNullOrWhiteSpace(item.ExpectedSectionReference) ||
                           result.SectionReference.Contains(item.ExpectedSectionReference, StringComparison.OrdinalIgnoreCase);

        var keywordMatch = item.ExpectedKeywords is not { Count: > 0 } ||
                           item.ExpectedKeywords.Any(k => result.Content.Contains(k, StringComparison.OrdinalIgnoreCase));

        return docMatch && sectionMatch && keywordMatch;
    }

    private static RelevanceDistribution BuildDistribution(
        List<double> scores,
        int relevantCount,
        int weaklyRelevantCount,
        int insufficientCount)
    {
        if (scores.Count == 0)
            return new RelevanceDistribution(0, 0, 0, 0, 0, 0, 0);

        scores.Sort();
        var mid = scores.Count / 2;
        var median = scores.Count % 2 == 0
            ? (scores[mid - 1] + scores[mid]) / 2.0
            : scores[mid];

        return new RelevanceDistribution(
            Min: Math.Round(scores[0], 4),
            Max: Math.Round(scores[^1], 4),
            Mean: Math.Round(scores.Average(), 4),
            Median: Math.Round(median, 4),
            RelevantCount: relevantCount,
            WeaklyRelevantCount: weaklyRelevantCount,
            InsufficientCount: insufficientCount);
    }

    private static HashSet<string> TokenizeSimple(string text) =>
        text.Split([' ', '\r', '\n', '\t', '.', ',', ';', ':', '!', '?'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.ToLowerInvariant())
            .Where(t => t.Length >= 3)
            .ToHashSet(StringComparer.Ordinal);
}
