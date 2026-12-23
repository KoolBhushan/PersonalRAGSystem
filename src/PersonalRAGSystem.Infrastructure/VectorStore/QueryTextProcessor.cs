using System.Text;

namespace PersonalRAGSystem.Infrastructure.VectorStore;

/// <summary>
/// Modular text normalization, lightweight stemming, exact-phrase matching, and near-duplicate detection
/// for hybrid retrieval without external NLP dependencies.
/// </summary>
public static class QueryTextProcessor
{
    private static readonly char[] TokenSeparators =
        [' ', '\r', '\n', '\t', '.', ',', ';', ':', '!', '?', '(', ')', '[', ']', '{', '}', '"', '\'', '-', '_', '/'];

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a", "an", "and", "are", "as", "at", "be", "by", "can", "could", "did", "do", "does",
        "during", "for", "from", "had", "has", "have", "how", "in", "into", "is", "it", "its",
        "may", "might", "more", "most", "of", "on", "or", "should", "such", "than", "that",
        "the", "their", "them", "then", "there", "these", "they", "this", "those", "to", "was",
        "were", "what", "when", "where", "which", "who", "why", "will", "with", "would",
        "additional", "between", "about", "after", "before", "also", "been", "being"
    };

    public static string NormalizeText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var normalized = text.Normalize(NormalizationForm.FormKC).Trim();
        var sb = new StringBuilder(normalized.Length);
        var lastWasSpace = false;

        foreach (var ch in normalized)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!lastWasSpace)
                {
                    sb.Append(' ');
                    lastWasSpace = true;
                }
            }
            else
            {
                sb.Append(char.ToLowerInvariant(ch));
                lastWasSpace = false;
            }
        }

        return sb.ToString();
    }

    public static IReadOnlyList<string> TokenizeOrdered(string text)
    {
        var normalized = NormalizeText(text);
        if (normalized.Length == 0)
            return [];

        return normalized
            .Split(TokenSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length >= 2 && !StopWords.Contains(t))
            .Select(StemToken)
            .Where(t => t.Length >= 2)
            .ToArray();
    }

    public static HashSet<string> Tokenize(string text) =>
        TokenizeOrdered(text).ToHashSet(StringComparer.Ordinal);

    public static string StemToken(string token)
    {
        if (token.Length <= 4)
            return token;

        if (token.EndsWith("ies", StringComparison.Ordinal) && token.Length > 5)
            return token[..^3] + "y";

        if (token.EndsWith("ing", StringComparison.Ordinal) && token.Length > 6)
            return token[..^3];

        if (token.EndsWith("ed", StringComparison.Ordinal) && token.Length > 5)
            return token[..^2];

        if (token.EndsWith("es", StringComparison.Ordinal) && token.Length > 4)
            return token[..^2];

        if (token.EndsWith('s') && !token.EndsWith("ss", StringComparison.Ordinal) && token.Length > 4)
            return token[..^1];

        return token;
    }

    /// <summary>
    /// Computes saturated BM25-like keyword overlap combined with optional exact phrase boost.
    /// </summary>
    public static double ComputeKeywordScore(
        string normalizedQuery,
        IReadOnlyCollection<string> queryTerms,
        string content,
        double exactPhraseBoost)
    {
        if (queryTerms.Count == 0 || string.IsNullOrWhiteSpace(content))
            return 0.0;

        var contentOrdered = TokenizeOrdered(content);
        if (contentOrdered.Count == 0)
            return 0.0;

        var freq = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var term in contentOrdered)
        {
            freq[term] = freq.TryGetValue(term, out var count) ? count + 1 : 1;
        }

        // Saturated term frequency weighting (BM25-style TF saturation without corpus IDF dependency)
        const double k1 = 1.2;
        double scoreSum = 0.0;
        foreach (var qTerm in queryTerms)
        {
            if (freq.TryGetValue(qTerm, out var tf))
            {
                scoreSum += (tf * (k1 + 1.0)) / (tf + k1);
            }
        }

        var normalizedBase = scoreSum / (queryTerms.Count * (k1 + 1.0) / (1.0 + k1));

        // Exact phrase / multi-word query match boost
        double phraseBonus = 0.0;
        if (exactPhraseBoost > 0 && normalizedQuery.Length >= 6)
        {
            var normalizedContent = NormalizeText(content);
            if (normalizedContent.Contains(normalizedQuery, StringComparison.Ordinal))
            {
                phraseBonus = exactPhraseBoost;
            }
        }

        return Math.Clamp(normalizedBase + phraseBonus, 0.0, 1.0);
    }

    public static double ComputeJaccardSimilarity(HashSet<string> a, HashSet<string> b)
    {
        if (a.Count == 0 || b.Count == 0)
            return 0.0;

        var intersection = a.Count(b.Contains);
        var union = a.Count + b.Count - intersection;
        return union == 0 ? 0.0 : (double)intersection / union;
    }
}
