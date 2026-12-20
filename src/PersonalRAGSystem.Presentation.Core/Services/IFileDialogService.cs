namespace PersonalRAGSystem.Presentation.Core.Services;

/// <summary>
/// Abstraction for asynchronously selecting one or more knowledge documents from disk.
/// </summary>
public interface IFileDialogService
{
    Task<IReadOnlyList<string>> PickDocumentFilesAsync(CancellationToken cancellationToken);
}
