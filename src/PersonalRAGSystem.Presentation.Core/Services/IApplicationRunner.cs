using PersonalRAGSystem.Application.Features.Chat.Commands;
using PersonalRAGSystem.Application.Features.Chat.Dtos;
using PersonalRAGSystem.Application.Features.Documents.Commands;
using PersonalRAGSystem.Application.Features.Documents.Dtos;

namespace PersonalRAGSystem.Presentation.Core.Services;

/// <summary>
/// Executes Application use cases within an explicit DI scope for WPF operations.
/// </summary>
public interface IApplicationRunner
{
    Task<IReadOnlyList<DocumentSummaryDto>> ListDocumentsAsync(CancellationToken cancellationToken);
    Task<IngestDocumentResult> IngestDocumentAsync(IngestDocumentCommand command, CancellationToken cancellationToken);
    Task<IngestDocumentsBatchResult> IngestDocumentsBatchAsync(IngestDocumentsBatchCommand command, CancellationToken cancellationToken);
    Task<SyncEmbeddingsResult> SyncEmbeddingsWithActiveModelAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new SyncEmbeddingsResult(0, 0, 0, []));
    Task DeleteDocumentAsync(DeleteDocumentCommand command, CancellationToken cancellationToken);
    Task<AskQuestionResponseDto> AskQuestionAsync(AskQuestionCommand command, CancellationToken cancellationToken);
    Task<AskQuestionResponseDto> AskQuestionStreamingAsync(AskQuestionCommand command, Func<string, Task> onTextDelta, CancellationToken cancellationToken);
}
