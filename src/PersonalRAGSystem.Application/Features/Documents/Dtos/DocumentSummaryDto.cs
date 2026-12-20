using PersonalRAGSystem.Domain.Enums;

namespace PersonalRAGSystem.Application.Features.Documents.Dtos;

public sealed record DocumentSummaryDto(
    Guid Id,
    string Title,
    string FileName,
    string SourcePath,
    DocumentFormat Format,
    DocumentStatus Status,
    string? FailureReason,
    int ChunkCount,
    IReadOnlyList<string> AllowedRoles,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? LastIndexedAtUtc);
