using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace PersonalRAGSystem.Infrastructure.AI;

/// <summary>
/// Offline, deterministic MEAI embedding generator using normalized feature hashing.
/// Allows the application and tests to run without external model servers or API keys.
/// </summary>
public sealed partial class DeterministicEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    private const int Dimensions = 256;

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a", "an", "and", "are", "as", "at", "be", "by", "can", "could", "did", "do", "does",
        "during", "for", "from", "had", "has", "have", "how", "in", "into", "is", "it", "its",
        "may", "might", "more", "most", "of", "on", "or", "should", "such", "than", "that",
        "the", "their", "them", "then", "there", "these", "they", "this", "those", "to", "was",
        "were", "what", "when", "where", "which", "who", "why", "will", "with", "would",
        "additional", "between", "about", "after", "before", "also", "been", "being"
    };

    public EmbeddingGeneratorMetadata Metadata { get; } =
        new("LocalDeterministic", null, "deterministic-hash-256", Dimensions);

    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(values);

        var embeddings = new GeneratedEmbeddings<Embedding<float>>();
        foreach (var text in values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            embeddings.Add(new Embedding<float>(ComputeVector(text ?? string.Empty)));
        }

        return Task.FromResult(embeddings);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }

    private static float[] ComputeVector(string text)
    {
        var vector = new float[Dimensions];
        var tokens = TokenRegex().Matches(text.ToLowerInvariant());

        foreach (Match match in tokens)
        {
            var token = match.Value;
            if (StopWords.Contains(token))
                continue;

            AddFeature(vector, token, 1.0f);

            // Character trigrams improve partial/morphological matching offline.
            for (var i = 0; i <= token.Length - 3; i++)
            {
                AddFeature(vector, token.Substring(i, 3), 0.35f);
            }
        }

        var sumSquares = 0.0;
        for (var i = 0; i < vector.Length; i++)
            sumSquares += vector[i] * vector[i];

        var norm = (float)Math.Sqrt(sumSquares);
        if (norm > 0f)
        {
            for (var i = 0; i < vector.Length; i++)
                vector[i] /= norm;
        }
        else
        {
            vector[0] = 1.0f;
        }

        return vector;
    }

    private static void AddFeature(float[] vector, string feature, float weight)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(feature));
        var index = BitConverter.ToUInt32(hash, 0) % Dimensions;
        var sign = (hash[4] & 1) == 0 ? 1.0f : -1.0f;
        vector[index] += sign * weight;
    }

    [GeneratedRegex(@"[a-z0-9]{2,}", RegexOptions.Compiled)]
    private static partial Regex TokenRegex();
}

/// <summary>
/// Offline, deterministic MEAI chat client that synthesizes extractive grounded answers from retrieved context blocks.
/// </summary>
public sealed class DeterministicGroundedChatClient : IChatClient
{
    public ChatClientMetadata Metadata { get; } =
        new("LocalDeterministic", null, "deterministic-extractive-v1");

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        cancellationToken.ThrowIfCancellationRequested();

        var userMessage = messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? string.Empty;
        var sources = ParseContextBlocks(userMessage);

        string answer;
        if (sources.Count == 0)
        {
            answer = "I do not know based on the provided documents.";
        }
        else
        {
            var sb = new StringBuilder();
            sb.AppendLine("Based on the authorized enterprise documents:");
            sb.AppendLine();

            foreach (var source in sources.Take(3))
            {
                sb.AppendLine($"- {source.Snippet}");
            }

            answer = sb.ToString().Trim();
        }

        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, answer))
        {
            ModelId = "deterministic-extractive-v1",
            Usage = new UsageDetails
            {
                InputTokenCount = Math.Max(1, userMessage.Length / 4),
                OutputTokenCount = Math.Max(1, answer.Length / 4)
            }
        };

        return Task.FromResult(response);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        var text = response.Text ?? string.Empty;
        if (!string.IsNullOrEmpty(text))
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, text)
            {
                ModelId = response.ModelId
            };
        }

        if (response.Usage is not null)
        {
            var usageUpdate = new ChatResponseUpdate(ChatRole.Assistant, string.Empty)
            {
                ModelId = response.ModelId
            };
            usageUpdate.Contents.Add(new UsageContent(response.Usage));
            yield return usageUpdate;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }

    private static List<(string Citation, string Snippet)> ParseContextBlocks(string prompt)
    {
        var results = new List<(string Citation, string Snippet)>();
        const string openTag = "<source citation=\"";
        const string closeTag = "</source>";

        var pos = 0;
        while (true)
        {
            var start = prompt.IndexOf(openTag, pos, StringComparison.Ordinal);
            if (start < 0)
                break;

            var quoteEnd = prompt.IndexOf('"', start + openTag.Length);
            if (quoteEnd < 0)
                break;

            var tagEnd = prompt.IndexOf('>', quoteEnd);
            if (tagEnd < 0)
                break;

            var end = prompt.IndexOf(closeTag, tagEnd, StringComparison.Ordinal);
            if (end < 0)
                break;

            var citation = prompt.Substring(start + openTag.Length, quoteEnd - (start + openTag.Length));
            var content = prompt.Substring(tagEnd + 1, end - (tagEnd + 1)).Trim();
            var snippet = content.Length <= 220 ? content : string.Concat(content.AsSpan(0, 217), "...");

            results.Add((citation, snippet));
            pos = end + closeTag.Length;
        }

        return results;
    }
}
