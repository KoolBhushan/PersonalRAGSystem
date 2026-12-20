using PersonalRAGSystem.Domain.Exceptions;

namespace PersonalRAGSystem.Domain.ValueObjects;

/// <summary>
/// Represents a grounded source citation supporting an assistant answer.
/// </summary>
public sealed record Citation
{
    public Guid DocumentId { get; }
    public string DocumentTitle { get; }
    public string SectionReference { get; }
    public int? PageNumber { get; }
    public string Snippet { get; }
    public double RelevanceScore { get; }

    public Citation(
        Guid documentId,
        string documentTitle,
        string sectionReference,
        int? pageNumber,
        string snippet,
        double relevanceScore)
    {
        if (documentId == Guid.Empty)
            throw new DomainException("Citation DocumentId cannot be empty.");

        if (string.IsNullOrWhiteSpace(documentTitle))
            throw new DomainException("Citation DocumentTitle is required.");

        if (string.IsNullOrWhiteSpace(snippet))
            throw new DomainException("Citation Snippet is required.");

        DocumentId = documentId;
        DocumentTitle = documentTitle.Trim();
        SectionReference = string.IsNullOrWhiteSpace(sectionReference) ? "General" : sectionReference.Trim();
        PageNumber = pageNumber is > 0 ? pageNumber : null;
        Snippet = snippet.Trim();
        RelevanceScore = relevanceScore;
    }
}
