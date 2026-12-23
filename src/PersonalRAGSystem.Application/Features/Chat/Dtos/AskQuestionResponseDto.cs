using PersonalRAGSystem.Application.Abstractions.AI;
using PersonalRAGSystem.Application.Abstractions.Diagnostics;

namespace PersonalRAGSystem.Application.Features.Chat.Dtos;

public sealed record CitationDto(
    Guid DocumentId,
    string DocumentTitle,
    string SectionReference,
    int? PageNumber,
    string Snippet,
    double RelevanceScore);

public sealed record AskQuestionResponseDto(
    string Answer,
    bool HasGroundedSources,
    IReadOnlyList<CitationDto> Citations,
    string ModelId,
    int? PromptTokens,
    int? CompletionTokens,
    long? LatencyMs = null,
    GroundingStatus? GroundingStatus = null,
    double? GroundingSupportRatio = null,
    string? ConflictWarning = null,
    Guid? ConversationId = null,
    string? RewrittenQuery = null,
    bool WasQueryRewritten = false,
    QueryDiagnostics? Diagnostics = null);
