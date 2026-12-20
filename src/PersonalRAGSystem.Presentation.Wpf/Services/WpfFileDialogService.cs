using Microsoft.Win32;
using PersonalRAGSystem.Presentation.Core.Services;

namespace PersonalRAGSystem.Presentation.Wpf.Services;

public sealed class WpfFileDialogService : IFileDialogService
{
    public Task<IReadOnlyList<string>> PickDocumentFilesAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var dialog = new OpenFileDialog
        {
            Title = "Select Knowledge Document(s)",
            Filter = "Supported Documents (*.pdf;*.docx;*.md;*.markdown;*.txt;*.json)|*.pdf;*.docx;*.md;*.markdown;*.txt;*.json|All Files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = true
        };

        IReadOnlyList<string> result = dialog.ShowDialog() == true ? dialog.FileNames : [];
        return Task.FromResult(result);
    }
}
