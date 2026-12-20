using PersonalRAGSystem.Domain.Exceptions;

namespace PersonalRAGSystem.Domain.Entities;

/// <summary>
/// Represents an indexed text segment extracted from a <see cref="KnowledgeDocument"/>.
/// </summary>
public sealed class DocumentChunk
{
    public Guid Id { get; private set; }
    public Guid DocumentId { get; private set; }
    public int ChunkIndex { get; private set; }
    public string SectionReference { get; private set; }
    public int? PageNumber { get; private set; }
    public string Content { get; private set; }
    public int TokenEstimate { get; private set; }

    // Parameterless constructor for ORM materialization.
    private DocumentChunk()
    {
        SectionReference = string.Empty;
        Content = string.Empty;
    }

    private DocumentChunk(
        Guid id,
        Guid documentId,
        int chunkIndex,
        string sectionReference,
        int? pageNumber,
        string content)
    {
        if (id == Guid.Empty)
            throw new DomainException("Chunk Id cannot be empty.");

        if (documentId == Guid.Empty)
            throw new DomainException("Chunk DocumentId cannot be empty.");

        if (chunkIndex < 0)
            throw new DomainException("ChunkIndex cannot be negative.");

        if (string.IsNullOrWhiteSpace(content))
            throw new DomainException("Chunk Content cannot be empty.");

        Id = id;
        DocumentId = documentId;
        ChunkIndex = chunkIndex;
        SectionReference = string.IsNullOrWhiteSpace(sectionReference) ? "General" : sectionReference.Trim();
        PageNumber = pageNumber is > 0 ? pageNumber : null;
        Content = content.Trim();
        TokenEstimate = Math.Max(1, Content.Length / 4);
    }

    public static DocumentChunk Create(
        Guid documentId,
        int chunkIndex,
        string sectionReference,
        int? pageNumber,
        string content) =>
        new(Guid.NewGuid(), documentId, chunkIndex, sectionReference, pageNumber, content);
}
