namespace PersonalRAGSystem.Domain.Enums;

/// <summary>
/// Indexing lifecycle state of a knowledge document.
/// </summary>
public enum DocumentStatus
{
    Pending = 0,
    Indexed = 1,
    Failed = 2
}
