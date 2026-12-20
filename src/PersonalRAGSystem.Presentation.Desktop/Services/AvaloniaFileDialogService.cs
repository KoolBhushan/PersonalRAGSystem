using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using PersonalRAGSystem.Presentation.Core.Services;

namespace PersonalRAGSystem.Presentation.Desktop.Services;

public sealed class AvaloniaFileDialogService : IFileDialogService
{
    private static readonly FilePickerFileType SupportedDocumentsType = new("Supported Documents")
    {
        Patterns = ["*.pdf", "*.docx", "*.md", "*.markdown", "*.txt", "*.json"]
    };

    public async Task<IReadOnlyList<string>> PickDocumentFilesAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var mainWindow = (Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        var topLevel = TopLevel.GetTopLevel(mainWindow);
        if (topLevel?.StorageProvider is null)
            return [];

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select Knowledge Document(s)",
            AllowMultiple = true,
            FileTypeFilter = [SupportedDocumentsType, FilePickerFileTypes.All]
        });

        return files
            .Select(f => f.TryGetLocalPath())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Cast<string>()
            .ToArray();
    }
}
