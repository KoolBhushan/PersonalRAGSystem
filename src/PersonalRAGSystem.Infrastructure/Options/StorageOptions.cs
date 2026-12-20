namespace PersonalRAGSystem.Infrastructure.Options;

public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    public string ConnectionString { get; init; } = "Data Source=knowledge_assistant.db";
}
