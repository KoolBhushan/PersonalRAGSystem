namespace PersonalRAGSystem.Domain.Enums;

/// <summary>
/// Supported source document formats for knowledge ingestion.
/// </summary>
public enum DocumentFormat
{
    Text = 0,
    Markdown = 1,
    Pdf = 2,
    Docx = 3,
    Json = 4
}
