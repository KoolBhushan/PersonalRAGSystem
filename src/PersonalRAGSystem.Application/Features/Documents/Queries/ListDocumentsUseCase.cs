using PersonalRAGSystem.Application.Abstractions.Persistence;
using PersonalRAGSystem.Application.Features.Documents.Dtos;

namespace PersonalRAGSystem.Application.Features.Documents.Queries;

/// <summary>
/// Lists all knowledge documents in the library.
/// </summary>
public sealed class ListDocumentsUseCase
{
    private readonly IDocumentRepository _documentRepository;

    public ListDocumentsUseCase(IDocumentRepository documentRepository)
    {
        _documentRepository = documentRepository;
    }

    public async Task<IReadOnlyList<DocumentSummaryDto>> ExecuteAsync(CancellationToken cancellationToken)
    {
        var documents = await _documentRepository.ListAllAsync(cancellationToken);

        return documents
            .OrderByDescending(d => d.LastIndexedAtUtc ?? d.CreatedAtUtc)
            .Select(d => new DocumentSummaryDto(
                d.Id,
                d.Title,
                d.FileName,
                d.SourcePath,
                d.Format,
                d.Status,
                d.FailureReason,
                d.Chunks.Count,
                d.AllowedRoles.ToArray(),
                d.CreatedAtUtc,
                d.LastIndexedAtUtc))
            .ToArray();
    }
}
