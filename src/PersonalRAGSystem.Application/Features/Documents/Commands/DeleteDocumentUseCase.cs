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

    public DeleteDocumentUseCase(IDocumentRepository documentRepository, IVectorStore vectorStore)
    {
        _documentRepository = documentRepository;
        _vectorStore = vectorStore;
    }

    public async Task ExecuteAsync(DeleteDocumentCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command.DocumentId == Guid.Empty)
            throw new ArgumentException("DocumentId cannot be empty.", nameof(command));

        await _vectorStore.DeleteByDocumentIdAsync(command.DocumentId, cancellationToken);
        await _documentRepository.DeleteAsync(command.DocumentId, cancellationToken);
    }
}
