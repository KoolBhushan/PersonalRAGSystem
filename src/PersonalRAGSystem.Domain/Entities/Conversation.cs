using PersonalRAGSystem.Domain.Enums;
using PersonalRAGSystem.Domain.Exceptions;

namespace PersonalRAGSystem.Domain.Entities;

/// <summary>
/// Aggregate root representing a user-scoped multi-turn RAG conversation.
/// </summary>
public sealed class Conversation
{
    private readonly List<ConversationMessage> _messages = [];

    public Guid Id { get; private set; }
    public string UserId { get; private set; }
    public string Title { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public IReadOnlyCollection<ConversationMessage> Messages => _messages.AsReadOnly();

    private Conversation()
    {
        UserId = string.Empty;
        Title = string.Empty;
    }

    private Conversation(Guid id, string userId, string title, DateTimeOffset createdAtUtc)
    {
        if (id == Guid.Empty)
            throw new DomainException("Conversation Id cannot be empty.");
        if (string.IsNullOrWhiteSpace(userId))
            throw new DomainException("UserId is required.");

        Id = id;
        UserId = userId.Trim();
        Title = string.IsNullOrWhiteSpace(title) ? "New Conversation" : title.Trim();
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = createdAtUtc;
    }

    public static Conversation Create(string userId, string title, DateTimeOffset createdAtUtc) =>
        new(Guid.NewGuid(), userId, title, createdAtUtc);

    public ConversationMessage AddMessage(
        ConversationRole role,
        string content,
        DateTimeOffset timestampUtc,
        string? rewrittenQuery = null,
        IEnumerable<Guid>? referencedDocumentIds = null)
    {
        var message = ConversationMessage.Create(
            Id,
            UserId,
            role,
            content,
            timestampUtc,
            rewrittenQuery,
            referencedDocumentIds);

        _messages.Add(message);
        UpdatedAtUtc = timestampUtc;
        return message;
    }

    public void Clear(DateTimeOffset timestampUtc)
    {
        _messages.Clear();
        UpdatedAtUtc = timestampUtc;
    }
}
