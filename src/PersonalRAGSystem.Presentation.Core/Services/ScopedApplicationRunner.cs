using PersonalRAGSystem.Application.Features.Chat.Commands;
using PersonalRAGSystem.Application.Features.Chat.Dtos;
using PersonalRAGSystem.Application.Features.Documents.Commands;
using PersonalRAGSystem.Application.Features.Documents.Dtos;
using PersonalRAGSystem.Application.Features.Documents.Queries;
using Microsoft.Extensions.DependencyInjection;

namespace PersonalRAGSystem.Presentation.Core.Services;

/// <summary>
/// Executes Application use cases inside explicit DI scopes on background threads
/// so synchronous SQLite/vector/embedding work never blocks the WPF UI thread.
/// </summary>
public sealed class ScopedApplicationRunner : IApplicationRunner
{
    private readonly IServiceScopeFactory _scopeFactory;

    public ScopedApplicationRunner(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public Task<IReadOnlyList<DocumentSummaryDto>> ListDocumentsAsync(CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var useCase = scope.ServiceProvider.GetRequiredService<ListDocumentsUseCase>();
            return await useCase.ExecuteAsync(cancellationToken);
        }, cancellationToken);

    public Task<IngestDocumentResult> IngestDocumentAsync(
        IngestDocumentCommand command,
        CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var useCase = scope.ServiceProvider.GetRequiredService<IngestDocumentUseCase>();
            return await useCase.ExecuteAsync(command, cancellationToken);
        }, cancellationToken);

    public Task<IngestDocumentsBatchResult> IngestDocumentsBatchAsync(
        IngestDocumentsBatchCommand command,
        CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var useCase = scope.ServiceProvider.GetRequiredService<IngestDocumentsBatchUseCase>();
            return await useCase.ExecuteAsync(command, cancellationToken);
        }, cancellationToken);

    public Task<SyncEmbeddingsResult> SyncEmbeddingsWithActiveModelAsync(CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var useCase = scope.ServiceProvider.GetRequiredService<SyncEmbeddingsWithActiveModelUseCase>();
            return await useCase.ExecuteAsync(cancellationToken);
        }, cancellationToken);

    public Task DeleteDocumentAsync(
        DeleteDocumentCommand command,
        CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var useCase = scope.ServiceProvider.GetRequiredService<DeleteDocumentUseCase>();
            await useCase.ExecuteAsync(command, cancellationToken);
        }, cancellationToken);

    public Task<AskQuestionResponseDto> AskQuestionAsync(
        AskQuestionCommand command,
        CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var useCase = scope.ServiceProvider.GetRequiredService<AskQuestionUseCase>();
            return await useCase.ExecuteAsync(command, cancellationToken);
        }, cancellationToken);

    public Task<AskQuestionResponseDto> AskQuestionStreamingAsync(
        AskQuestionCommand command,
        Func<string, Task> onTextDelta,
        CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var useCase = scope.ServiceProvider.GetRequiredService<AskQuestionUseCase>();
            return await useCase.ExecuteStreamingAsync(command, onTextDelta, cancellationToken);
        }, cancellationToken);
}
