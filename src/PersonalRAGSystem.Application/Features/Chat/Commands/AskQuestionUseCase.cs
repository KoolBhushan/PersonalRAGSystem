using System.Diagnostics;
using PersonalRAGSystem.Application.Abstractions.AI;
using PersonalRAGSystem.Application.Abstractions.Diagnostics;
using PersonalRAGSystem.Application.Abstractions.Persistence;
using PersonalRAGSystem.Application.Abstractions.Security;
using PersonalRAGSystem.Application.Abstractions.Time;
using PersonalRAGSystem.Application.Abstractions.VectorStore;
using PersonalRAGSystem.Application.Features.Chat.Dtos;
using PersonalRAGSystem.Application.Features.Chat.QueryRewriting;
using PersonalRAGSystem.Application.Features.Chat.Validation;
using PersonalRAGSystem.Domain.Entities;
using PersonalRAGSystem.Domain.Enums;

namespace PersonalRAGSystem.Application.Features.Chat.Commands;

/// <summary>
/// Answers user questions using only retrieved, access-controlled knowledge chunks with explicit citations.
/// </summary>
public sealed class AskQuestionUseCase
{
    public const int MaxQuestionLength = 2000;

    public const string InsufficientKnowledgeMessage =
        "I do not know. No relevant information was found in the documents you are authorized to access.";

    private readonly IDocumentRepository _documentRepository;
    private readonly IVectorStore _vectorStore;
    private readonly IEmbeddingService _embeddingService;
    private readonly IChatCompletionService _chatCompletionService;
    private readonly IUserContextProvider _userContextProvider;
    private readonly IDocumentAuthorizationService? _authorizationService;
    private readonly IGroundingValidator _groundingValidator;
    private readonly IConversationRepository? _conversationRepository;
    private readonly IQueryRewriter _queryRewriter;
    private readonly IDateTimeProvider? _dateTimeProvider;
    private readonly IRagDiagnosticsSink? _diagnosticsSink;

    public AskQuestionUseCase(
        IDocumentRepository documentRepository,
        IVectorStore vectorStore,
        IEmbeddingService embeddingService,
        IChatCompletionService chatCompletionService,
        IUserContextProvider userContextProvider,
        IDocumentAuthorizationService? authorizationService = null,
        IGroundingValidator? groundingValidator = null,
        IConversationRepository? conversationRepository = null,
        IQueryRewriter? queryRewriter = null,
        IDateTimeProvider? dateTimeProvider = null,
        IRagDiagnosticsSink? diagnosticsSink = null)
    {
        _documentRepository = documentRepository;
        _vectorStore = vectorStore;
        _embeddingService = embeddingService;
        _chatCompletionService = chatCompletionService;
        _userContextProvider = userContextProvider;
        _authorizationService = authorizationService;
        _groundingValidator = groundingValidator ?? new GroundingValidator();
        _conversationRepository = conversationRepository;
        _queryRewriter = queryRewriter ?? new ContextualQueryRewriter();
        _dateTimeProvider = dateTimeProvider;
        _diagnosticsSink = diagnosticsSink;
    }

    public Task<AskQuestionResponseDto> ExecuteAsync(
        AskQuestionCommand command,
        CancellationToken cancellationToken) =>
        ExecuteInternalAsync(command, onTextDelta: null, cancellationToken);

    public Task<AskQuestionResponseDto> ExecuteStreamingAsync(
        AskQuestionCommand command,
        Func<string, Task> onTextDelta,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(onTextDelta);
        return ExecuteInternalAsync(command, onTextDelta, cancellationToken);
    }

    private async Task<AskQuestionResponseDto> ExecuteInternalAsync(
        AskQuestionCommand command,
        Func<string, Task>? onTextDelta,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.Question))
            throw new ArgumentException("Question cannot be empty.", nameof(command));

        var totalSw = Stopwatch.StartNew();
        var trimmedQuestion = command.Question.Trim();
        if (trimmedQuestion.Length > MaxQuestionLength)
            throw new ArgumentException($"Question cannot exceed {MaxQuestionLength} characters.", nameof(command));

        var topK = Math.Clamp(command.TopK, 1, 20);
        var retrievalOptions = command.RetrievalOptions ?? new RetrievalOptions
        {
            TopK = topK,
            MinimumRelevanceThreshold = command.MinimumScore
        };

        var now = _dateTimeProvider?.UtcNow ?? DateTimeOffset.UtcNow;

        // Enforce document-level permissions BEFORE embedding, query rewriting, or vector retrieval on every request.
        IReadOnlyCollection<Guid> authorizedDocumentIds;
        var currentUser = _userContextProvider.GetCurrentUser();
        if (_authorizationService is not null)
        {
            var decision = await _authorizationService.AuthorizeRetrievalAsync(cancellationToken);
            currentUser = decision.User;
            authorizedDocumentIds = decision.AuthorizedDocumentIds;
        }
        else
        {
            authorizedDocumentIds = await _documentRepository.GetAuthorizedDocumentIdsAsync(currentUser, cancellationToken);
        }

        // Load or create user-scoped conversation and rewrite follow-up queries if needed.
        Conversation? conversation = null;
        var isNewConversation = false;
        IReadOnlyList<ConversationMessage> recentHistory = [];

        if (_conversationRepository is not null)
        {
            if (command.ConversationId is Guid convId && convId != Guid.Empty)
            {
                conversation = await _conversationRepository.GetByIdAsync(convId, currentUser.UserId, cancellationToken);
            }

            if (conversation is null)
            {
                var title = trimmedQuestion.Length <= 60 ? trimmedQuestion : trimmedQuestion[..60].Trim() + "...";
                conversation = Conversation.Create(currentUser.UserId, title, now);
                isNewConversation = true;
            }
            else
            {
                recentHistory = conversation.Messages
                    .OrderByDescending(m => m.TimestampUtc)
                    .Take(6)
                    .OrderBy(m => m.TimestampUtc)
                    .ToArray();
            }
        }

        var rewrite = await _queryRewriter.RewriteAsync(trimmedQuestion, recentHistory, cancellationToken);
        var retrievalQuery = rewrite.StandaloneQuery;

        if (authorizedDocumentIds.Count == 0)
        {
            if (onTextDelta is not null)
                await onTextDelta(InsufficientKnowledgeMessage);

            await PersistConversationTurnAsync(
                conversation,
                isNewConversation,
                trimmedQuestion,
                rewrite,
                InsufficientKnowledgeMessage,
                [],
                now,
                cancellationToken);

            return new AskQuestionResponseDto(
                InsufficientKnowledgeMessage,
                HasGroundedSources: false,
                Citations: [],
                ModelId: "none",
                PromptTokens: null,
                CompletionTokens: null,
                ConversationId: conversation?.Id,
                RewrittenQuery: rewrite.WasRewritten ? rewrite.StandaloneQuery : null,
                WasQueryRewritten: rewrite.WasRewritten);
        }

        var activeEmbedding = _embeddingService.GetActiveModelDescriptor();
        var retrievalSw = Stopwatch.StartNew();
        var queryEmbedding = await _embeddingService.GenerateEmbeddingAsync(retrievalQuery, cancellationToken);

        var retrieved = await _vectorStore.SearchAsync(
            retrievalQuery,
            queryEmbedding,
            authorizedDocumentIds,
            retrievalOptions,
            activeEmbedding.ConfigKey,
            command.MetadataFilter,
            cancellationToken);
        retrievalSw.Stop();

        if (retrieved.Count == 0)
        {
            if (onTextDelta is not null)
                await onTextDelta(InsufficientKnowledgeMessage);

            await PersistConversationTurnAsync(
                conversation,
                isNewConversation,
                trimmedQuestion,
                rewrite,
                InsufficientKnowledgeMessage,
                [],
                now,
                cancellationToken);

            return new AskQuestionResponseDto(
                InsufficientKnowledgeMessage,
                HasGroundedSources: false,
                Citations: [],
                ModelId: "none",
                PromptTokens: null,
                CompletionTokens: null,
                ConversationId: conversation?.Id,
                RewrittenQuery: rewrite.WasRewritten ? rewrite.StandaloneQuery : null,
                WasQueryRewritten: rewrite.WasRewritten);
        }

        // Enforce maximum context token budget while preserving highest-ranked chunks.
        var maxContextChars = Math.Max(400, retrievalOptions.MaxContextTokens * 4);
        var usedChars = 0;
        var boundedRetrieved = new List<VectorSearchResult>(retrieved.Count);
        foreach (var item in retrieved)
        {
            if (boundedRetrieved.Count > 0 && usedChars + item.Content.Length > maxContextChars)
                break;

            boundedRetrieved.Add(item);
            usedChars += item.Content.Length;
        }

        var contextItems = boundedRetrieved
            .Select(r => new GroundedContextItem(
                r.DocumentId,
                r.DocumentTitle,
                r.SectionReference,
                r.PageNumber,
                r.Content,
                r.Score,
                r.ChunkId))
            .ToArray();

        var answerRequest = new GroundedAnswerRequest(retrievalQuery, contextItems);
        var completion = onTextDelta is null
            ? await _chatCompletionService.GenerateGroundedAnswerAsync(answerRequest, cancellationToken)
            : await _chatCompletionService.GenerateGroundedAnswerStreamingAsync(answerRequest, onTextDelta, cancellationToken);

        var validation = _groundingValidator.Validate(retrievalQuery, completion.Answer, contextItems);

        totalSw.Stop();
        var queryDiag = new QueryDiagnostics(
            conversation?.Id,
            rewrite.WasRewritten,
            rewrite.DurationMs,
            retrievalSw.ElapsedMilliseconds,
            boundedRetrieved.Count,
            boundedRetrieved.Select(r => Math.Round(r.Score, 4)).ToArray(),
            completion.LatencyMs ?? 0,
            totalSw.ElapsedMilliseconds,
            validation.Status,
            validation.SupportRatio);
        _diagnosticsSink?.RecordQuery(queryDiag);

        if (!validation.IsSupported || validation.SupportingChunkIds.Count == 0)
        {
            await PersistConversationTurnAsync(
                conversation,
                isNewConversation,
                trimmedQuestion,
                rewrite,
                validation.ValidatedAnswer,
                [],
                now,
                cancellationToken);

            return new AskQuestionResponseDto(
                validation.ValidatedAnswer,
                HasGroundedSources: false,
                Citations: [],
                ModelId: completion.ModelId,
                PromptTokens: completion.PromptTokens,
                CompletionTokens: completion.CompletionTokens,
                LatencyMs: completion.LatencyMs,
                GroundingStatus: validation.Status,
                GroundingSupportRatio: validation.SupportRatio,
                ConflictWarning: validation.ConflictSummary,
                ConversationId: conversation?.Id,
                RewrittenQuery: rewrite.WasRewritten ? rewrite.StandaloneQuery : null,
                WasQueryRewritten: rewrite.WasRewritten,
                Diagnostics: queryDiag);
        }

        var supportingSet = validation.SupportingChunkIds.ToHashSet();
        var citations = boundedRetrieved
            .Where(r => supportingSet.Contains(r.ChunkId))
            .Select(r => new CitationDto(
                r.DocumentId,
                r.DocumentTitle,
                r.SectionReference,
                r.PageNumber,
                CreateSnippet(r.Content),
                Math.Round(r.Score, 4)))
            .ToArray();

        await PersistConversationTurnAsync(
            conversation,
            isNewConversation,
            trimmedQuestion,
            rewrite,
            validation.ValidatedAnswer,
            citations.Select(c => c.DocumentId).Distinct().ToArray(),
            now,
            cancellationToken);

        return new AskQuestionResponseDto(
            validation.ValidatedAnswer,
            HasGroundedSources: citations.Length > 0,
            Citations: citations,
            ModelId: completion.ModelId,
            PromptTokens: completion.PromptTokens,
            CompletionTokens: completion.CompletionTokens,
            LatencyMs: completion.LatencyMs,
            GroundingStatus: validation.Status,
            GroundingSupportRatio: validation.SupportRatio,
            ConflictWarning: validation.ConflictSummary,
            ConversationId: conversation?.Id,
            RewrittenQuery: rewrite.WasRewritten ? rewrite.StandaloneQuery : null,
            WasQueryRewritten: rewrite.WasRewritten,
            Diagnostics: queryDiag);
    }

    private async Task PersistConversationTurnAsync(
        Conversation? conversation,
        bool isNewConversation,
        string originalQuestion,
        QueryRewriteResult rewrite,
        string assistantAnswer,
        IReadOnlyCollection<Guid> referencedDocumentIds,
        DateTimeOffset timestampUtc,
        CancellationToken cancellationToken)
    {
        if (_conversationRepository is null || conversation is null)
            return;

        conversation.AddMessage(
            ConversationRole.User,
            originalQuestion,
            timestampUtc,
            rewrite.WasRewritten ? rewrite.StandaloneQuery : null);

        conversation.AddMessage(
            ConversationRole.Assistant,
            assistantAnswer,
            timestampUtc,
            referencedDocumentIds: referencedDocumentIds);

        if (isNewConversation)
            await _conversationRepository.AddAsync(conversation, cancellationToken);
        else
            await _conversationRepository.UpdateAsync(conversation, cancellationToken);
    }

    private static string CreateSnippet(string content)
    {
        const int maxSnippetLength = 240;
        var singleLine = content.Replace("\r", " ", StringComparison.Ordinal)
                                .Replace("\n", " ", StringComparison.Ordinal)
                                .Trim();

        return singleLine.Length <= maxSnippetLength
            ? singleLine
            : string.Concat(singleLine.AsSpan(0, maxSnippetLength - 3), "...");
    }
}
