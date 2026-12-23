using PersonalRAGSystem.Domain.Enums;
using PersonalRAGSystem.Domain.Exceptions;

namespace PersonalRAGSystem.Domain.Entities;

/// <summary>
/// Represents a single turn inside a multi-turn RAG conversation.
/// </summary>
public sealed class ConversationMessage
{
    private readonly List<Guid> _referencedDocumentIds = [];

    public Guid Id { get; private set; }
    public Guid ConversationId { get; private set; }
    public string UserId { get; private set; }
    public ConversationRole Role { get; private set; }
    public string Content { get; private set; }
    public string? RewrittenQuery { get; private set; }
    public DateTimeOffset TimestampUtc { get; private set; }

    public IReadOnlyCollection<Guid> ReferencedDocumentIds => _referencedDocumentIds.AsReadOnly();

    private ConversationMessage()
    {
        UserId = string.Empty;
        Content = string.Empty;
    }

    private ConversationMessage(
        Guid id,
        Guid conversationId,
        string userId,
        ConversationRole role,
        string content,
        string? rewrittenQuery,
        IEnumerable<Guid>? referencedDocumentIds,
        DateTimeOffset timestampUtc)
    {
        if (id == Guid.Empty)
            throw new DomainException("Message Id cannot be empty.");
        if (conversationId == Guid.Empty)
            throw new DomainException("ConversationId cannot be empty.");
        if (string.IsNullOrWhiteSpace(userId))
            throw new DomainException("UserId is required.");
        if (string.IsNullOrWhiteSpace(content))
            throw new DomainException("Message content cannot be empty.");

        Id = id;
        ConversationId = conversationId;
        UserId = userId.Trim();
        Role = role;
        Content = content.Trim();
        RewrittenQuery = string.IsNullOrWhiteSpace(rewrittenQuery) ? null : rewrittenQuery.Trim();
        TimestampUtc = timestampUtc;

        if (referencedDocumentIds is not null)
        {
            _referencedDocumentIds.AddRange(referencedDocumentIds.Where(g => g != Guid.Empty).Distinct());
        }
    }

    public static ConversationMessage Create(
        Guid conversationId,
        string userId,
        ConversationRole role,
        string content,
        DateTimeOffset timestampUtc,
        string? rewrittenQuery = null,
        IEnumerable<Guid>? referencedDocumentIds = null) =>
        new(Guid.NewGuid(), conversationId, userId, role, content, rewrittenQuery, referencedDocumentIds, timestampUtc);
}
