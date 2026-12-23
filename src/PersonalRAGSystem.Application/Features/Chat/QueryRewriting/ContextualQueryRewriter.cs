using System.Diagnostics;
using System.Text.RegularExpressions;
using PersonalRAGSystem.Application.Abstractions.AI;
using PersonalRAGSystem.Domain.Entities;
using PersonalRAGSystem.Domain.Enums;

namespace PersonalRAGSystem.Application.Features.Chat.QueryRewriting;

/// <summary>
/// Deterministic context-aware query rewriter that expands follow-up or elliptical questions
/// (e.g. "What about sick leave?") using the most recent relevant user topic without inheriting
/// irrelevant history on topic shifts.
/// </summary>
public sealed partial class ContextualQueryRewriter : IQueryRewriter
{
    private static readonly string[] FollowUpPrefixes =
    [
        "what about", "how about", "and what about", "and ", "also ", "regarding that",
        "in that case", "for that", "why?", "how?", "when?", "who?", "explain more",
        "tell me more", "elaborate", "clarify", "what else"
    ];

    private static readonly HashSet<string> AnaphoricTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "it", "its", "they", "them", "their", "that", "those", "this", "these", "same", "above", "previous"
    };

    public Task<QueryRewriteResult> RewriteAsync(
        string question,
        IReadOnlyList<ConversationMessage> recentHistory,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        cancellationToken.ThrowIfCancellationRequested();

        var sw = Stopwatch.StartNew();
        var trimmed = question.Trim();

        if (recentHistory is null || recentHistory.Count == 0)
        {
            sw.Stop();
            return Task.FromResult(new QueryRewriteResult(trimmed, trimmed, WasRewritten: false, sw.ElapsedMilliseconds));
        }

        var lastUserQuestion = recentHistory
            .Where(m => m.Role == ConversationRole.User)
            .OrderByDescending(m => m.TimestampUtc)
            .Select(m => m.RewrittenQuery ?? m.Content)
            .FirstOrDefault();

        if (string.IsNullOrWhiteSpace(lastUserQuestion) || !LooksLikeFollowUp(trimmed))
        {
            sw.Stop();
            return Task.FromResult(new QueryRewriteResult(trimmed, trimmed, WasRewritten: false, sw.ElapsedMilliseconds));
        }

        var topicKeywords = ExtractTopicContext(lastUserQuestion);
        if (string.IsNullOrWhiteSpace(topicKeywords))
        {
            sw.Stop();
            return Task.FromResult(new QueryRewriteResult(trimmed, trimmed, WasRewritten: false, sw.ElapsedMilliseconds));
        }

        var rewritten = $"{trimmed.TrimEnd('?', '.')} (context: {topicKeywords})?";
        sw.Stop();

        return Task.FromResult(new QueryRewriteResult(trimmed, rewritten, WasRewritten: true, sw.ElapsedMilliseconds));
    }

    private static bool LooksLikeFollowUp(string question)
    {
        var lower = question.ToLowerInvariant();
        if (FollowUpPrefixes.Any(p => lower.StartsWith(p, StringComparison.Ordinal)))
            return true;

        var words = WordRegex().Matches(lower).Select(m => m.Value).ToArray();
        if (words.Length <= 5 && words.Any(AnaphoricTokens.Contains))
            return true;

        return words.Length <= 3 && question.EndsWith('?');
    }

    private static string ExtractTopicContext(string previousQuestion)
    {
        // Strip any prior "(context: ...)" suffix so chained follow-ups stay concise
        var clean = Regex.Replace(previousQuestion, @"\(context:[^)]*\)\??", string.Empty).Trim();
        if (clean.Length > 140)
            clean = clean[..140].Trim();

        return clean.TrimEnd('?', '.');
    }

    [GeneratedRegex(@"[a-z]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex WordRegex();
}
