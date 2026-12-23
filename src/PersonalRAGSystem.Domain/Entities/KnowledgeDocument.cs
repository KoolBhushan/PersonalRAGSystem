using PersonalRAGSystem.Domain.Enums;
using PersonalRAGSystem.Domain.Exceptions;
using PersonalRAGSystem.Domain.ValueObjects;

namespace PersonalRAGSystem.Domain.Entities;

/// <summary>
/// Aggregate root representing a controlled enterprise knowledge document and its indexed chunks.
/// </summary>
public sealed class KnowledgeDocument
{
    private readonly List<string> _allowedRoles = [];
    private readonly List<DocumentChunk> _chunks = [];

    public Guid Id { get; private set; }
    public string Title { get; private set; }
    public string FileName { get; private set; }
    public string SourcePath { get; private set; }
    public DocumentFormat Format { get; private set; }
    public string ContentHash { get; private set; }
    public DocumentStatus Status { get; private set; }
    public string? FailureReason { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset? LastIndexedAtUtc { get; private set; }
    public string? EmbeddingProvider { get; private set; }
    public string? EmbeddingModel { get; private set; }
    public string? EmbeddingModelVersion { get; private set; }
    public int? EmbeddingDimensions { get; private set; }
    public string? EmbeddingConfigKey { get; private set; }
    public bool RequiresReindex { get; private set; }

    public IReadOnlyCollection<string> AllowedRoles => _allowedRoles.AsReadOnly();
    public IReadOnlyCollection<DocumentChunk> Chunks => _chunks.AsReadOnly();

    // Parameterless constructor for ORM materialization.
    private KnowledgeDocument()
    {
        Title = string.Empty;
        FileName = string.Empty;
        SourcePath = string.Empty;
        ContentHash = string.Empty;
    }

    private KnowledgeDocument(
        Guid id,
        string title,
        string fileName,
        string sourcePath,
        DocumentFormat format,
        string contentHash,
        IEnumerable<string>? allowedRoles,
        DateTimeOffset createdAtUtc)
    {
        if (id == Guid.Empty)
            throw new DomainException("Document Id cannot be empty.");

        if (string.IsNullOrWhiteSpace(title))
            throw new DomainException("Document Title is required.");

        if (string.IsNullOrWhiteSpace(fileName))
            throw new DomainException("Document FileName is required.");

        if (string.IsNullOrWhiteSpace(sourcePath))
            throw new DomainException("Document SourcePath is required.");

        if (string.IsNullOrWhiteSpace(contentHash))
            throw new DomainException("Document ContentHash is required.");

        Id = id;
        Title = title.Trim();
        FileName = fileName.Trim();
        SourcePath = sourcePath.Trim();
        Format = format;
        ContentHash = contentHash.Trim();
        Status = DocumentStatus.Pending;
        CreatedAtUtc = createdAtUtc;

        SetAllowedRoles(allowedRoles);
    }

    public static KnowledgeDocument Create(
        string title,
        string fileName,
        string sourcePath,
        DocumentFormat format,
        string contentHash,
        IEnumerable<string>? allowedRoles,
        DateTimeOffset createdAtUtc) =>
        new(Guid.NewGuid(), title, fileName, sourcePath, format, contentHash, allowedRoles, createdAtUtc);

    /// <summary>
    /// Atomically replaces all chunks during indexing or re-indexing so stale chunks are never retained.
    /// </summary>
    public void ReplaceChunks(
        IEnumerable<DocumentChunk> newChunks,
        string contentHash,
        DateTimeOffset indexedAtUtc,
        EmbeddingMetadata? embeddingMetadata = null)
    {
        ArgumentNullException.ThrowIfNull(newChunks);

        if (string.IsNullOrWhiteSpace(contentHash))
            throw new DomainException("ContentHash is required when indexing.");

        var chunkList = newChunks.ToList();
        if (chunkList.Count == 0)
            throw new DomainException("An indexed document must produce at least one chunk.");

        if (chunkList.Any(c => c.DocumentId != Id))
            throw new DomainException("All chunks must belong to this document.");

        _chunks.Clear();
        _chunks.AddRange(chunkList);

        ContentHash = contentHash.Trim();
        Status = DocumentStatus.Indexed;
        FailureReason = null;
        LastIndexedAtUtc = indexedAtUtc;
        RequiresReindex = false;

        if (embeddingMetadata is not null)
        {
            EmbeddingProvider = embeddingMetadata.Provider;
            EmbeddingModel = embeddingMetadata.ModelName;
            EmbeddingModelVersion = embeddingMetadata.ModelVersion;
            EmbeddingDimensions = embeddingMetadata.Dimensions > 0 ? embeddingMetadata.Dimensions : null;
            EmbeddingConfigKey = embeddingMetadata.ConfigKey;
        }
    }

    public void MarkRequiresReindex()
    {
        RequiresReindex = true;
    }

    public bool HasEmbeddingMismatch(
        string provider,
        string modelName,
        string? modelVersion = null,
        int? dimensions = null)
    {
        if (Status != DocumentStatus.Indexed)
            return false;

        if (RequiresReindex)
            return true;

        if (string.IsNullOrWhiteSpace(EmbeddingProvider) || string.IsNullOrWhiteSpace(EmbeddingModel))
            return true;

        if (!string.Equals(EmbeddingProvider, provider, StringComparison.OrdinalIgnoreCase))
            return true;

        if (!string.Equals(EmbeddingModel, modelName, StringComparison.OrdinalIgnoreCase))
            return true;

        if (!string.IsNullOrWhiteSpace(modelVersion) &&
            !string.IsNullOrWhiteSpace(EmbeddingModelVersion) &&
            !string.Equals(EmbeddingModelVersion, modelVersion, StringComparison.OrdinalIgnoreCase))
            return true;

        if (dimensions is > 0 && EmbeddingDimensions is > 0 && EmbeddingDimensions != dimensions)
            return true;

        return false;
    }

    public void MarkFailed(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainException("Failure reason is required.");

        Status = DocumentStatus.Failed;
        FailureReason = reason.Trim();
    }

    public void UpdateAccessRoles(IEnumerable<string>? roles) => SetAllowedRoles(roles);

    public bool CanBeAccessedBy(UserContext user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.HasAccessTo(_allowedRoles);
    }

    private void SetAllowedRoles(IEnumerable<string>? roles)
    {
        _allowedRoles.Clear();
        if (roles is null)
            return;

        var normalized = roles
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => r.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase);

        _allowedRoles.AddRange(normalized);
    }
}
