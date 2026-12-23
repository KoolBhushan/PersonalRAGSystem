using System.Text.RegularExpressions;
using PersonalRAGSystem.Application.Abstractions.AI;

namespace PersonalRAGSystem.Application.Features.Chat.Validation;

/// <summary>
/// Deterministic application-level grounding validator that verifies claim support,
/// filters unsupported citations, flags fabricated numbers, and detects conflicting chunks.
/// </summary>
public sealed partial class GroundingValidator : IGroundingValidator
{
    private const string InsufficientAnswer =
        "I do not know based on the provided documents. The retrieved sources do not contain sufficient verifiable evidence.";

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "about", "after", "also", "based", "because", "been", "being", "between", "could", "document",
        "documents", "does", "during", "from", "have", "here", "into", "more", "most", "only",
        "provided", "should", "such", "than", "that", "their", "them", "then", "there", "these",
        "they", "this", "those", "through", "under", "using", "were", "what", "when", "where",
        "which", "while", "with", "would"
    };

    public GroundingValidationResult Validate(
        string question,
        string answer,
        IReadOnlyList<GroundedContextItem> retrievedContext)
    {
        ArgumentNullException.ThrowIfNull(retrievedContext);

        if (retrievedContext.Count == 0 || string.IsNullOrWhiteSpace(answer))
        {
            return new GroundingValidationResult(
                GroundingStatus.InsufficientEvidence,
                IsSupported: false,
                SupportRatio: 0.0,
                HasConflictingEvidence: false,
                ConflictSummary: null,
                SupportingChunkIds: [],
                ValidatedAnswer: InsufficientAnswer);
        }

        var trimmedAnswer = answer.Trim();
        if (IsRefusalAnswer(trimmedAnswer))
        {
            return new GroundingValidationResult(
                GroundingStatus.InsufficientEvidence,
                IsSupported: false,
                SupportRatio: 0.0,
                HasConflictingEvidence: false,
                ConflictSummary: null,
                SupportingChunkIds: [],
                ValidatedAnswer: trimmedAnswer);
        }

        var answerTerms = ExtractSignificantTerms(trimmedAnswer);
        var answerNumbers = ExtractNumbers(trimmedAnswer);

        var allContextText = string.Join(" ", retrievedContext.Select(c => c.Content));
        var contextTerms = ExtractSignificantTerms(allContextText);
        var contextNumbers = ExtractNumbers(allContextText);

        // 1. Check whether any numeric values in the answer were fabricated (not present in any retrieved chunk)
        var unsupportedNumbers = answerNumbers
            .Where(n => !contextNumbers.Contains(n))
            .ToArray();

        // 2. Measure lexical support ratio of answer terms present in retrieved context
        var supportedTermCount = answerTerms.Count(contextTerms.Contains);
        var supportRatio = answerTerms.Count > 0
            ? (double)supportedTermCount / answerTerms.Count
            : 1.0;

        // 3. Identify which retrieved chunks actually support the answer
        var supportingChunkIds = new List<Guid>();
        foreach (var chunk in retrievedContext)
        {
            var chunkTerms = ExtractSignificantTerms(chunk.Content);
            var chunkNumbers = ExtractNumbers(chunk.Content);
            var termMatches = answerTerms.Count(chunkTerms.Contains);
            var numberMatches = answerNumbers.Count(chunkNumbers.Contains);

            if (termMatches >= 2 || numberMatches >= 1 || (answerTerms.Count <= 2 && termMatches >= 1))
                supportingChunkIds.Add(chunk.ChunkId);
        }

        if (supportingChunkIds.Count == 0 && supportRatio >= 0.25)
        {
            supportingChunkIds.Add(retrievedContext[0].ChunkId);
        }

        // 4. Detect conflicting numeric or policy evidence across retrieved chunks
        var conflictSummary = DetectConflicts(question, retrievedContext);
        var hasConflict = !string.IsNullOrWhiteSpace(conflictSummary);

        // If fabricated numbers or near-zero term support -> reject as unsupported
        if (unsupportedNumbers.Length > 0 || (answerTerms.Count >= 4 && supportRatio < 0.20))
        {
            return new GroundingValidationResult(
                GroundingStatus.Unsupported,
                IsSupported: false,
                SupportRatio: Math.Round(supportRatio, 4),
                HasConflictingEvidence: hasConflict,
                ConflictSummary: conflictSummary,
                SupportingChunkIds: [],
                ValidatedAnswer: InsufficientAnswer);
        }

        var finalAnswer = trimmedAnswer;
        if (hasConflict && !trimmedAnswer.Contains("conflict", StringComparison.OrdinalIgnoreCase))
        {
            finalAnswer = $"{trimmedAnswer}\n\nNote: {conflictSummary}";
        }

        var status = hasConflict
            ? GroundingStatus.ConflictingEvidence
            : supportRatio >= 0.45
                ? GroundingStatus.Grounded
                : GroundingStatus.PartiallySupported;

        return new GroundingValidationResult(
            status,
            IsSupported: true,
            SupportRatio: Math.Round(supportRatio, 4),
            HasConflictingEvidence: hasConflict,
            ConflictSummary: conflictSummary,
            SupportingChunkIds: supportingChunkIds,
            ValidatedAnswer: finalAnswer);
    }

    private static bool IsRefusalAnswer(string answer) =>
        answer.Contains("do not know", StringComparison.OrdinalIgnoreCase) ||
        answer.Contains("don't know", StringComparison.OrdinalIgnoreCase) ||
        answer.Contains("not contain enough information", StringComparison.OrdinalIgnoreCase) ||
        answer.Contains("no relevant information", StringComparison.OrdinalIgnoreCase);

    private static string? DetectConflicts(string question, IReadOnlyList<GroundedContextItem> chunks)
    {
        if (chunks.Count < 2)
            return null;

        var questionTerms = ExtractSignificantTerms(question);
        var relevantChunks = chunks
            .Select(c => new
            {
                Chunk = c,
                Terms = ExtractSignificantTerms(c.Content),
                Numbers = ExtractNumbers(c.Content)
            })
            .Where(x => questionTerms.Count == 0 || questionTerms.Any(x.Terms.Contains))
            .ToArray();

        if (relevantChunks.Length < 2)
            return null;

        var distinctNumbers = relevantChunks
            .SelectMany(x => x.Numbers)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        // If two chunks addressing the same topic state different standalone numbers, surface the conflict
        if (distinctNumbers.Length >= 2 &&
            relevantChunks.Count(x => x.Numbers.Count > 0) >= 2)
        {
            var sourceNames = relevantChunks
                .Where(x => x.Numbers.Count > 0)
                .Select(x => $"{x.Chunk.DocumentTitle} ({x.Chunk.SectionReference})")
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(3);

            return $"Retrieved sources contain differing figures ({string.Join(" vs. ", distinctNumbers.Take(3))}) across {string.Join(", ", sourceNames)}.";
        }

        var hasPermitted = relevantChunks.Any(x =>
            x.Chunk.Content.Contains("permitted", StringComparison.OrdinalIgnoreCase) ||
            x.Chunk.Content.Contains("allowed", StringComparison.OrdinalIgnoreCase));
        var hasProhibited = relevantChunks.Any(x =>
            x.Chunk.Content.Contains("prohibited", StringComparison.OrdinalIgnoreCase) ||
            x.Chunk.Content.Contains("not allowed", StringComparison.OrdinalIgnoreCase));

        if (hasPermitted && hasProhibited)
            return "Retrieved sources contain conflicting policy statements (both permitted/allowed and prohibited/not allowed).";

        return null;
    }

    private static HashSet<string> ExtractSignificantTerms(string text)
    {
        return WordRegex().Matches(text.ToLowerInvariant())
            .Select(m => m.Value)
            .Where(w => w.Length >= 4 && !StopWords.Contains(w))
            .ToHashSet(StringComparer.Ordinal);
    }

    private static HashSet<string> ExtractNumbers(string text) =>
        NumberRegex().Matches(text)
            .Select(m => m.Value)
            .ToHashSet(StringComparer.Ordinal);

    [GeneratedRegex(@"[a-z]{4,}", RegexOptions.CultureInvariant)]
    private static partial Regex WordRegex();

    [GeneratedRegex(@"\b\d+(?:\.\d+)?\b", RegexOptions.CultureInvariant)]
    private static partial Regex NumberRegex();
}
