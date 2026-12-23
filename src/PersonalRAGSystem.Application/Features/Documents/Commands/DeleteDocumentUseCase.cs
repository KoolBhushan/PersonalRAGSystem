using PersonalRAGSystem.Application.Abstractions.Persistence;
using PersonalRAGSystem.Application.Abstractions.VectorStore;

namespace PersonalRAGSystem.Application.Features.Documents.Commands;

public sealed record DeleteDocumentCommand(Guid DocumentId);

/// <summary>
/// Removes a document and all of its indexed vector chunks.
/// </summary>
public sealed class DeleteDocumentUseCase
{
    private readonly IDocumentRepository _documentRepository;
    private readonly IVectorStore _vectorStore;
    private readonly IUnitOfWork? _unitOfWork;

    public DeleteDocumentUseCase(
        IDocumentRepository documentRepository,
        IVectorStore vectorStore,
        IUnitOfWork? unitOfWork = null)
    {
        _documentRepository = documentRepository;
        _vectorStore = vectorStore;
        _unitOfWork = unitOfWork;
    }

    public async Task ExecuteAsync(DeleteDocumentCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command.DocumentId == Guid.Empty)
            throw new ArgumentException("DocumentId cannot be empty.", nameof(command));

        async Task DeleteCoreAsync(CancellationToken ct)
        {
            await _vectorStore.DeleteByDocumentIdAsync(command.DocumentId, ct);
            await _documentRepository.DeleteAsync(command.DocumentId, ct);
        }

        if (_unitOfWork is not null)
            await _unitOfWork.ExecuteInTransactionAsync(DeleteCoreAsync, cancellationToken);
        else
            await DeleteCoreAsync(cancellationToken);
    }
}
