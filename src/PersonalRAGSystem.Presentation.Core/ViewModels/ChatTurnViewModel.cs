using CommunityToolkit.Mvvm.ComponentModel;
using PersonalRAGSystem.Application.Features.Chat.Dtos;

namespace PersonalRAGSystem.Presentation.Core.ViewModels;

public sealed partial class ChatTurnViewModel : ObservableObject
{
    public string RoleLabel { get; }
    public bool IsUser { get; }

    [ObservableProperty]
    private string text;

    [ObservableProperty]
    private string? metadataLine;

    public IReadOnlyList<CitationDto> Citations { get; private set; }
    public DateTimeOffset Timestamp { get; }

    public ChatTurnViewModel(
        string roleLabel,
        bool isUser,
        string text,
        IReadOnlyList<CitationDto>? citations = null,
        string? metadataLine = null)
    {
        RoleLabel = roleLabel;
        IsUser = isUser;
        this.text = text;
        Citations = citations ?? [];
        this.metadataLine = metadataLine;
        Timestamp = DateTimeOffset.Now;
    }

    public void AppendText(string delta) => Text = string.Concat(Text, delta);

    public void SetCitations(IReadOnlyList<CitationDto> citations) => Citations = citations;
}
