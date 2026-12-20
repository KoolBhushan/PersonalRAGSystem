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
    long? LatencyMs = null);
