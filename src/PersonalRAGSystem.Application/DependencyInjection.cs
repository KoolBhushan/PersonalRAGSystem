using PersonalRAGSystem.Application.Features.Chat.Commands;
using PersonalRAGSystem.Application.Features.Documents.Commands;
using PersonalRAGSystem.Application.Features.Documents.Queries;
using Microsoft.Extensions.DependencyInjection;

namespace PersonalRAGSystem.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IngestDocumentUseCase>();
        services.AddScoped<IngestDocumentsBatchUseCase>();
        services.AddScoped<DeleteDocumentUseCase>();
        services.AddScoped<ListDocumentsUseCase>();
        services.AddScoped<AskQuestionUseCase>();

        return services;
    }
}
