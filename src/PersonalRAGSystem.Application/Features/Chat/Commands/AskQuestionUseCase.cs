using PersonalRAGSystem.Application.Abstractions.AI;
using PersonalRAGSystem.Application.Abstractions.Persistence;
using PersonalRAGSystem.Application.Abstractions.Security;
using PersonalRAGSystem.Application.Abstractions.VectorStore;
using PersonalRAGSystem.Application.Features.Chat.Dtos;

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

    public AskQuestionUseCase(
        IDocumentRepository documentRepository,
        IVectorStore vectorStore,
        IEmbeddingService embeddingService,
        IChatCompletionService chatCompletionService,
        IUserContextProvider userContextProvider)
    {
        _documentRepository = documentRepository;
        _vectorStore = vectorStore;
        _embeddingService = embeddingService;
        _chatCompletionService = chatCompletionService;
        _userContextProvider = userContextProvider;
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

        var trimmedQuestion = command.Question.Trim();
        if (trimmedQuestion.Length > MaxQuestionLength)
            throw new ArgumentException($"Question cannot exceed {MaxQuestionLength} characters.", nameof(command));

        var topK = Math.Clamp(command.TopK, 1, 20);
        var currentUser = _userContextProvider.GetCurrentUser();

        // Enforce document-level permissions BEFORE retrieval.
        var authorizedDocumentIds = await _documentRepository.GetAuthorizedDocumentIdsAsync(
            currentUser,
            cancellationToken);

        if (authorizedDocumentIds.Count == 0)
        {
            if (onTextDelta is not null)
                await onTextDelta(InsufficientKnowledgeMessage);

            return new AskQuestionResponseDto(
                InsufficientKnowledgeMessage,
                HasGroundedSources: false,
                Citations: [],
                ModelId: "none",
                PromptTokens: null,
                CompletionTokens: null);
        }

        var queryEmbedding = await _embeddingService.GenerateEmbeddingAsync(trimmedQuestion, cancellationToken);

        var retrieved = await _vectorStore.SearchAsync(
            trimmedQuestion,
            queryEmbedding,
            authorizedDocumentIds,
            topK,
            command.MinimumScore,
            cancellationToken);

        if (retrieved.Count == 0)
        {
            if (onTextDelta is not null)
                await onTextDelta(InsufficientKnowledgeMessage);

            return new AskQuestionResponseDto(
                InsufficientKnowledgeMessage,
                HasGroundedSources: false,
                Citations: [],
                ModelId: "none",
                PromptTokens: null,
                CompletionTokens: null);
        }

        var contextItems = retrieved
            .Select(r => new GroundedContextItem(
                r.DocumentId,
                r.DocumentTitle,
                r.SectionReference,
                r.PageNumber,
                r.Content,
                r.Score))
            .ToArray();

        var answerRequest = new GroundedAnswerRequest(trimmedQuestion, contextItems);
        var completion = onTextDelta is null
            ? await _chatCompletionService.GenerateGroundedAnswerAsync(answerRequest, cancellationToken)
            : await _chatCompletionService.GenerateGroundedAnswerStreamingAsync(answerRequest, onTextDelta, cancellationToken);

        var citations = retrieved
            .Select(r => new CitationDto(
                r.DocumentId,
                r.DocumentTitle,
                r.SectionReference,
                r.PageNumber,
                CreateSnippet(r.Content),
                Math.Round(r.Score, 4)))
            .ToArray();

        return new AskQuestionResponseDto(
            completion.Answer,
            HasGroundedSources: true,
            Citations: citations,
            ModelId: completion.ModelId,
            PromptTokens: completion.PromptTokens,
            CompletionTokens: completion.CompletionTokens,
            LatencyMs: completion.LatencyMs);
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
