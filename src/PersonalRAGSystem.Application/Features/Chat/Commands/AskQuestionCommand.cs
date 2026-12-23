using PersonalRAGSystem.Application.Abstractions.VectorStore;

namespace PersonalRAGSystem.Application.Features.Chat.Commands;

public sealed record AskQuestionCommand(
    string Question,
    int TopK = 5,
    double MinimumScore = 0.20,
    RetrievalOptions? RetrievalOptions = null,
    RetrievalMetadataFilter? MetadataFilter = null,
    Guid? ConversationId = null);
