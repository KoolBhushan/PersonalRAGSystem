namespace PersonalRAGSystem.Application.Features.Documents.Commands;

/// <summary>
/// Ingests multiple documents in a single batch, continuing past individual file failures.
/// </summary>
public sealed class IngestDocumentsBatchUseCase
{
    private readonly IngestDocumentUseCase _singleIngest;

    public IngestDocumentsBatchUseCase(IngestDocumentUseCase singleIngest)
    {
        _singleIngest = singleIngest;
    }

    public async Task<IngestDocumentsBatchResult> ExecuteAsync(
        IngestDocumentsBatchCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command.FilePaths.Count == 0)
            throw new ArgumentException("At least one file path is required.", nameof(command));

        var distinctPaths = command.FilePaths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (distinctPaths.Length == 0)
            throw new ArgumentException("At least one valid file path is required.", nameof(command));

        var indexedCount = 0;
        var skippedCount = 0;
        var totalChunks = 0;
        var failures = new List<IngestDocumentFailure>();

        foreach (var path in distinctPaths)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var result = await _singleIngest.ExecuteAsync(
                    new IngestDocumentCommand(
                        path,
                        command.AllowedRoles,
                        command.ForceReindex,
                        command.ChunkingOptions),
                    cancellationToken);

                if (result.WasSkippedUnchanged)
                {
                    skippedCount++;
                }
                else
                {
                    indexedCount++;
                    totalChunks += result.ChunkCount;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                failures.Add(new IngestDocumentFailure(Path.GetFileName(path), ex.Message));
            }
        }

        return new IngestDocumentsBatchResult(
            distinctPaths.Length,
            indexedCount,
            skippedCount,
            totalChunks,
            failures);
    }
}
