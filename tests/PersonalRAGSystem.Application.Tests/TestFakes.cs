using PersonalRAGSystem.Application.Abstractions.AI;
using PersonalRAGSystem.Application.Abstractions.Ingestion;
using PersonalRAGSystem.Application.Abstractions.Persistence;
using PersonalRAGSystem.Application.Abstractions.Security;
using PersonalRAGSystem.Application.Abstractions.Time;
using PersonalRAGSystem.Application.Abstractions.VectorStore;
using PersonalRAGSystem.Domain.Entities;
using PersonalRAGSystem.Domain.Enums;
using PersonalRAGSystem.Domain.ValueObjects;

namespace PersonalRAGSystem.Application.Tests;

internal sealed class InMemoryDocumentRepository : IDocumentRepository
{
    public Dictionary<Guid, KnowledgeDocument> Store { get; } = [];

    public Task<KnowledgeDocument?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Store.GetValueOrDefault(id));

    public Task<KnowledgeDocument?> GetBySourcePathAsync(string sourcePath, CancellationToken cancellationToken) =>
        Task.FromResult(Store.Values.FirstOrDefault(d =>
            string.Equals(d.SourcePath, sourcePath, StringComparison.OrdinalIgnoreCase)));

    public Task<KnowledgeDocument?> GetByContentHashAsync(string contentHash, CancellationToken cancellationToken) =>
        Task.FromResult(Store.Values.FirstOrDefault(d =>
            d.Status == DocumentStatus.Indexed &&
            string.Equals(d.ContentHash, contentHash, StringComparison.Ordinal)));

    public Task<IReadOnlyList<KnowledgeDocument>> ListAllAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<KnowledgeDocument>>(Store.Values.ToArray());

    public Task<IReadOnlyList<Guid>> GetAuthorizedDocumentIdsAsync(UserContext user, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guid>>(
            Store.Values
                .Where(d => d.Status == DocumentStatus.Indexed && d.CanBeAccessedBy(user))
                .Select(d => d.Id)
                .ToArray());

    public Task AddAsync(KnowledgeDocument document, CancellationToken cancellationToken)
    {
        Store[document.Id] = document;
        return Task.CompletedTask;
    }

    public Task UpdateAsync(KnowledgeDocument document, CancellationToken cancellationToken)
    {
        Store[document.Id] = document;
        return Task.CompletedTask;
    }

    public Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        Store.Remove(id);
        return Task.CompletedTask;
    }
}

internal sealed class InMemoryVectorStore : IVectorStore
{
    public List<VectorRecord> Records { get; } = [];
    public IReadOnlyCollection<Guid>? LastSearchedAllowedDocumentIds { get; private set; }

    public Task ReplaceDocumentVectorsAsync(
        Guid documentId,
        IReadOnlyList<VectorRecord> records,
        CancellationToken cancellationToken)
    {
        Records.RemoveAll(r => r.DocumentId == documentId);
        Records.AddRange(records);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<VectorRecord>> GetByDocumentIdAsync(
        Guid documentId,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<VectorRecord>>(
            Records.Where(r => r.DocumentId == documentId).ToArray());

    public Task DeleteByDocumentIdAsync(Guid documentId, CancellationToken cancellationToken)
    {
        Records.RemoveAll(r => r.DocumentId == documentId);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<VectorSearchResult>> SearchAsync(
        string queryText,
        float[] queryEmbedding,
        IReadOnlyCollection<Guid> allowedDocumentIds,
        int topK,
        double minimumScore,
        CancellationToken cancellationToken)
    {
        LastSearchedAllowedDocumentIds = allowedDocumentIds.ToArray();

        var matches = Records
            .Where(r => allowedDocumentIds.Contains(r.DocumentId))
            .Where(r => r.Content.Contains(queryText, StringComparison.OrdinalIgnoreCase) ||
                        queryText.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                            .Any(term => r.Content.Contains(term, StringComparison.OrdinalIgnoreCase)))
            .Take(topK)
            .Select(r => new VectorSearchResult(
                r.ChunkId,
                r.DocumentId,
                r.DocumentTitle,
                r.SectionReference,
                r.PageNumber,
                r.Content,
                0.85))
            .Where(r => r.Score >= minimumScore)
            .ToArray();

        return Task.FromResult<IReadOnlyList<VectorSearchResult>>(matches);
    }
}

internal sealed class StubEmbeddingService : IEmbeddingService
{
    public Task<float[]> GenerateEmbeddingAsync(string text, CancellationToken cancellationToken) =>
        Task.FromResult(new[] { 1f, 0f, 0f });

    public Task<IReadOnlyList<float[]>> GenerateEmbeddingsAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<float[]>>(texts.Select(_ => new[] { 1f, 0f, 0f }).ToArray());
}

internal sealed class StubChatCompletionService : IChatCompletionService
{
    public int CallCount { get; private set; }

    public Task<GroundedAnswerResult> GenerateGroundedAnswerAsync(
        GroundedAnswerRequest request,
        CancellationToken cancellationToken)
    {
        CallCount++;
        var first = request.ContextItems[0];
        return Task.FromResult(new GroundedAnswerResult(
            $"Grounded answer from [{first.DocumentTitle}]: {first.Content}",
            "stub-model",
            100,
            25));
    }

    public async Task<GroundedAnswerResult> GenerateGroundedAnswerStreamingAsync(
        GroundedAnswerRequest request,
        Func<string, Task> onTextDelta,
        CancellationToken cancellationToken)
    {
        var result = await GenerateGroundedAnswerAsync(request, cancellationToken);
        await onTextDelta(result.Answer);
        return result;
    }
}

internal sealed class StubUserContextProvider(UserContext user) : IUserContextProvider
{
    private UserContext _user = user;
    public UserContext GetCurrentUser() => _user;
    public void SetCurrentUser(UserContext userContext) => _user = userContext;
}

internal sealed class StubDateTimeProvider(DateTimeOffset now) : IDateTimeProvider
{
    public DateTimeOffset UtcNow { get; set; } = now;
}

internal sealed class StubTextExtractor : ITextExtractor
{
    public Func<string, ExtractedDocument>? OnExtract { get; set; }
    public bool CanExtract(string filePath) => filePath.EndsWith(".md", StringComparison.OrdinalIgnoreCase);

    public Task<ExtractedDocument> ExtractAsync(string filePath, CancellationToken cancellationToken) =>
        Task.FromResult(OnExtract!(filePath));
}

internal sealed class SimpleChunker : IDocumentChunker
{
    public IReadOnlyList<DocumentChunk> Chunk(
        Guid documentId,
        IReadOnlyList<ExtractedSegment> segments,
        ChunkingOptions options) =>
        segments.Select((s, i) => DocumentChunk.Create(documentId, i, s.SectionReference, s.PageNumber, s.Text)).ToArray();
}
