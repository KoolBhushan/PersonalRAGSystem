using PersonalRAGSystem.Application.Features.Chat.Dtos;

namespace PersonalRAGSystem.Presentation.Core.ViewModels;

public sealed class ChatTurnViewModel
{
    public string RoleLabel { get; }
    public bool IsUser { get; }
    public string Text { get; }
    public string? MetadataLine { get; }
    public IReadOnlyList<CitationDto> Citations { get; }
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
        Text = text;
        Citations = citations ?? [];
        MetadataLine = metadataLine;
        Timestamp = DateTimeOffset.Now;
    }
}
