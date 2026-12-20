using PersonalRAGSystem.Application.Abstractions.AI;
using PersonalRAGSystem.Application.Abstractions.Security;
using PersonalRAGSystem.Application.Features.Chat.Commands;
using PersonalRAGSystem.Application.Features.Chat.Dtos;
using PersonalRAGSystem.Application.Features.Documents.Commands;
using PersonalRAGSystem.Application.Features.Documents.Dtos;
using PersonalRAGSystem.Domain.Enums;
using PersonalRAGSystem.Domain.ValueObjects;
using PersonalRAGSystem.Presentation.Core.Services;
using PersonalRAGSystem.Presentation.Core.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;

namespace PersonalRAGSystem.Presentation.Tests;

public sealed class MainWindowViewModelTests
{
    private sealed class FakeApplicationRunner : IApplicationRunner
    {
        public List<DocumentSummaryDto> Docs { get; } = [];
        public Func<AskQuestionCommand, AskQuestionResponseDto>? OnAsk { get; set; }
        public bool ShouldThrowOnAsk { get; set; }

        public Task<IReadOnlyList<DocumentSummaryDto>> ListDocumentsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DocumentSummaryDto>>(Docs.ToArray());

        public Task<IngestDocumentResult> IngestDocumentAsync(IngestDocumentCommand command, CancellationToken cancellationToken)
        {
            var id = Guid.NewGuid();
            Docs.Add(new DocumentSummaryDto(
                id,
                Path.GetFileNameWithoutExtension(command.FilePath),
                Path.GetFileName(command.FilePath),
                command.FilePath,
                DocumentFormat.Markdown,
                DocumentStatus.Indexed,
                null,
                3,
                command.AllowedRoles?.ToArray() ?? [],
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow));

            return Task.FromResult(new IngestDocumentResult(id, Path.GetFileNameWithoutExtension(command.FilePath), 3, false));
        }

        public async Task<IngestDocumentsBatchResult> IngestDocumentsBatchAsync(
            IngestDocumentsBatchCommand command,
            CancellationToken cancellationToken)
        {
            var count = 0;
            foreach (var filePath in command.FilePaths)
            {
                await IngestDocumentAsync(
                    new IngestDocumentCommand(filePath, command.AllowedRoles, command.ForceReindex, command.ChunkingOptions),
                    cancellationToken);
                count++;
            }

            return new IngestDocumentsBatchResult(command.FilePaths.Count, count, 0, count * 3, []);
        }

        public Task DeleteDocumentAsync(DeleteDocumentCommand command, CancellationToken cancellationToken)
        {
            Docs.RemoveAll(d => d.Id == command.DocumentId);
            return Task.CompletedTask;
        }

        public Task<AskQuestionResponseDto> AskQuestionAsync(AskQuestionCommand command, CancellationToken cancellationToken)
        {
            if (ShouldThrowOnAsk)
                throw new InvalidOperationException("Sensitive internal details");

            return Task.FromResult(OnAsk!(command));
        }

        public async Task<AskQuestionResponseDto> AskQuestionStreamingAsync(
            AskQuestionCommand command,
            Func<string, Task> onTextDelta,
            CancellationToken cancellationToken)
        {
            var response = await AskQuestionAsync(command, cancellationToken);
            await onTextDelta(response.Answer);
            return response;
        }
    }

    private sealed class FakeFileDialogService(params string[] pickedFiles) : IFileDialogService
    {
        public Task<IReadOnlyList<string>> PickDocumentFilesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>(pickedFiles);
    }

    private sealed class FakeUserContextProvider : IUserContextProvider
    {
        private UserContext _user = new("u1", "Default", ["Student"]);
        public UserContext GetCurrentUser() => _user;
        public void SetCurrentUser(UserContext userContext) => _user = userContext;
    }

    private sealed class FakeRoleCatalogService : IRoleCatalogService
    {
        public List<string> SavedRoles { get; } = [];
        public Task<IReadOnlyList<string>> LoadRolesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>(SavedRoles.ToArray());

        public Task SaveRolesAsync(IReadOnlyCollection<string> roles, CancellationToken cancellationToken)
        {
            SavedRoles.Clear();
            SavedRoles.AddRange(roles);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAiHealthAndSettingsService : IAiHealthAndSettingsService
    {
        public AiRuntimeSettings Settings { get; private set; } = new("Ollama", "http://localhost:11434", "qwen3.5:4b");
        public AiHealthStatus NextHealthStatus { get; set; } = new(true, "SYSTEM OK", "Ollama connected.");

        public AiRuntimeSettings GetSettings() => Settings;

        public Task UpdateOllamaSettingsAsync(
            string endpoint,
            string chatModel,
            CancellationToken cancellationToken,
            string? embeddingProvider = null,
            string? embeddingModel = null)
        {
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out _))
                throw new ArgumentException("Invalid URL.", nameof(endpoint));

            Settings = new AiRuntimeSettings(
                "Ollama",
                endpoint.TrimEnd('/'),
                chatModel.Trim(),
                embeddingProvider ?? Settings.EmbeddingProvider,
                embeddingModel ?? Settings.EmbeddingModel);
            return Task.CompletedTask;
        }

        public Task<AiHealthStatus> CheckHealthAsync(CancellationToken cancellationToken) =>
            Task.FromResult(NextHealthStatus);
    }

    [Fact]
    public async Task AskQuestionCommand_PopulatesChatHistoryAndCitations()
    {
        var runner = new FakeApplicationRunner
        {
            OnAsk = _ => new AskQuestionResponseDto(
                "Use MFA for VPN access.",
                HasGroundedSources: true,
                [new CitationDto(Guid.NewGuid(), "VPN Guide", "Setup", 2, "Enable MFA before connecting.", 0.91)],
                "deterministic-extractive-v1",
                50,
                15,
                1250)
        };

        var vm = new MainWindowViewModel(
            runner,
            new FakeFileDialogService(),
            new FakeUserContextProvider(),
            new FakeRoleCatalogService(),
            new FakeAiHealthAndSettingsService(),
            NullLogger<MainWindowViewModel>.Instance);

        vm.QuestionText = "How do I connect to VPN?";
        await vm.AskQuestionCommand.ExecuteAsync(null);

        Assert.Equal(string.Empty, vm.QuestionText);
        Assert.Equal(2, vm.ChatHistory.Count);
        Assert.True(vm.ChatHistory[0].IsUser);
        Assert.False(vm.ChatHistory[1].IsUser);
        Assert.Contains("Tokens: 65 (50 in / 15 out)", vm.ChatHistory[1].MetadataLine);
        Assert.Contains("Latency: 1.25 s", vm.ChatHistory[1].MetadataLine);
        var citation = Assert.Single(vm.SelectedCitations);
        Assert.Equal("VPN Guide", citation.DocumentTitle);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task AskQuestionCommand_OnFailure_ShowsFriendlyErrorWithoutExposingExceptionDetails()
    {
        var runner = new FakeApplicationRunner { ShouldThrowOnAsk = true };
        var vm = new MainWindowViewModel(
            runner,
            new FakeFileDialogService(),
            new FakeUserContextProvider(),
            new FakeRoleCatalogService(),
            new FakeAiHealthAndSettingsService(),
            NullLogger<MainWindowViewModel>.Instance);

        vm.QuestionText = "Test failure";
        await vm.AskQuestionCommand.ExecuteAsync(null);

        Assert.NotNull(vm.ErrorMessage);
        Assert.DoesNotContain("Sensitive internal details", vm.ErrorMessage);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task UploadAndDeleteCommands_UpdateDocumentsCollection_AndRoleSwitchUpdatesUserContext()
    {
        var runner = new FakeApplicationRunner();
        var userProvider = new FakeUserContextProvider();
        var vm = new MainWindowViewModel(
            runner,
            new FakeFileDialogService(Path.Combine("docs", "policy.md")),
            userProvider,
            new FakeRoleCatalogService(),
            new FakeAiHealthAndSettingsService(),
            NullLogger<MainWindowViewModel>.Instance);

        vm.SelectedRoleProfile = "HR";
        Assert.Contains("HR", userProvider.GetCurrentUser().Roles);

        await vm.UploadDocumentCommand.ExecuteAsync(null);
        Assert.Single(vm.Documents);

        vm.SelectedDocument = vm.Documents[0];
        await vm.DeleteSelectedDocumentCommand.ExecuteAsync(null);
        Assert.Empty(vm.Documents);
    }

    [Fact]
    public async Task UploadDocumentCommand_WithMultipleSelectedFiles_LoadsAllDocuments()
    {
        var runner = new FakeApplicationRunner();
        var vm = new MainWindowViewModel(
            runner,
            new FakeFileDialogService(Path.Combine("docs", "a.md"), Path.Combine("docs", "b.pdf"), Path.Combine("docs", "c.json")),
            new FakeUserContextProvider(),
            new FakeRoleCatalogService(),
            new FakeAiHealthAndSettingsService(),
            NullLogger<MainWindowViewModel>.Instance);

        await vm.UploadDocumentCommand.ExecuteAsync(null);

        Assert.Equal(3, vm.Documents.Count);
        Assert.Contains("Indexed 3 document(s)", vm.StatusMessage);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task StudentIsDefaultRole_AndAddCustomRole_HealthCheck_AndSettingsWork()
    {
        var aiService = new FakeAiHealthAndSettingsService
        {
            NextHealthStatus = new AiHealthStatus(false, "MODEL MISSING", "Model not found.")
        };

        var roleCatalog = new FakeRoleCatalogService();
        var vm = new MainWindowViewModel(
            new FakeApplicationRunner(),
            new FakeFileDialogService(),
            new FakeUserContextProvider(),
            roleCatalog,
            aiService,
            NullLogger<MainWindowViewModel>.Instance);

        Assert.Equal("Student", vm.SelectedRoleProfile);
        Assert.Contains("Student", vm.AvailableRoleProfiles);

        // Add custom role (and verify persistence)
        vm.CustomRoleText = "Researcher";
        await vm.AddCustomRoleCommand.ExecuteAsync(null);
        Assert.Equal("Researcher", vm.SelectedRoleProfile);
        Assert.Contains("Researcher", vm.AvailableRoleProfiles);
        Assert.Contains("Researcher", roleCatalog.SavedRoles);
        Assert.Equal(string.Empty, vm.CustomRoleText);

        // Health check unhealthy -> not SYSTEM OK
        await vm.CheckSystemHealthCommand.ExecuteAsync(null);
        Assert.False(vm.IsSystemHealthy);
        Assert.Equal("MODEL MISSING", vm.SystemStatusText);

        // Save settings (including neural embeddings toggle) and become healthy
        aiService.NextHealthStatus = new AiHealthStatus(true, "SYSTEM OK", "Connected.");
        vm.ToggleSettingsCommand.Execute(null);
        Assert.True(vm.IsSettingsOpen);

        vm.OllamaEndpointText = "http://127.0.0.1:11434";
        vm.OllamaModelText = "llama3.2";
        vm.UseOllamaEmbeddings = true;
        vm.OllamaEmbeddingModelText = "nomic-embed-text";
        await vm.SaveAiSettingsCommand.ExecuteAsync(null);

        Assert.False(vm.IsSettingsOpen);
        Assert.True(vm.IsSystemHealthy);
        Assert.Equal("SYSTEM OK", vm.SystemStatusText);
        Assert.Equal("llama3.2", aiService.GetSettings().ChatModel);
        Assert.Equal("Ollama", aiService.GetSettings().EmbeddingProvider);

        // Clear chat
        vm.ChatHistory.Add(new ChatTurnViewModel("You", true, "Hello"));
        vm.ClearChatCommand.Execute(null);
        Assert.Empty(vm.ChatHistory);
        Assert.Empty(vm.SelectedCitations);
    }
}
