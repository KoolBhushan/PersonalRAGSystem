using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PersonalRAGSystem.Application.Abstractions.AI;
using PersonalRAGSystem.Application.Abstractions.Security;
using PersonalRAGSystem.Application.Features.Chat.Commands;
using PersonalRAGSystem.Application.Features.Chat.Dtos;
using PersonalRAGSystem.Application.Features.Documents.Commands;
using PersonalRAGSystem.Application.Features.Documents.Dtos;
using PersonalRAGSystem.Domain.ValueObjects;
using PersonalRAGSystem.Presentation.Core.Services;
using Microsoft.Extensions.Logging;

namespace PersonalRAGSystem.Presentation.Core.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private readonly IApplicationRunner _runner;
    private readonly IFileDialogService _fileDialogService;
    private readonly IUserContextProvider _userContextProvider;
    private readonly IRoleCatalogService _roleCatalogService;
    private readonly IAiHealthAndSettingsService _aiSettingsService;
    private readonly ILogger<MainWindowViewModel> _logger;
    private Guid? _currentConversationId;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UploadDocumentCommand))]
    [NotifyCanExecuteChangedFor(nameof(ReindexSelectedDocumentCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedDocumentCommand))]
    [NotifyCanExecuteChangedFor(nameof(AskQuestionCommand))]
    private bool isBusy;

    [ObservableProperty]
    private string statusMessage = "Ready";

    [ObservableProperty]
    private string? errorMessage;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReindexSelectedDocumentCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedDocumentCommand))]
    private DocumentSummaryDto? selectedDocument;

    [ObservableProperty]
    private string newDocumentAllowedRolesText = "Student";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AskQuestionCommand))]
    private string questionText = string.Empty;

    [ObservableProperty]
    private string selectedRoleProfile = "Student";

    [ObservableProperty]
    private string customRoleText = string.Empty;

    [ObservableProperty]
    private ChatTurnViewModel? selectedChatTurn;

    [ObservableProperty]
    private int totalChunkCount;

    [ObservableProperty]
    private bool isSystemHealthy;

    [ObservableProperty]
    private string systemStatusText = "CHECKING...";

    [ObservableProperty]
    private string systemStatusDetails = "Checking AI backend...";

    [ObservableProperty]
    private bool isSettingsOpen;

    [ObservableProperty]
    private string ollamaEndpointText = "http://localhost:11434";

    [ObservableProperty]
    private string ollamaModelText = "qwen3.5:4b";

    [ObservableProperty]
    private bool useOllamaEmbeddings;

    [ObservableProperty]
    private string ollamaEmbeddingModelText = "nomic-embed-text";

    public ObservableCollection<DocumentSummaryDto> Documents { get; } = [];
    public ObservableCollection<ChatTurnViewModel> ChatHistory { get; } = [];
    public ObservableCollection<CitationDto> SelectedCitations { get; } = [];

    public ObservableCollection<string> AvailableRoleProfiles { get; } =
    [
        "Student",
        "Employee",
        "HR",
        "Finance",
        "Engineering",
        "Admin"
    ];

    public MainWindowViewModel(
        IApplicationRunner runner,
        IFileDialogService fileDialogService,
        IUserContextProvider userContextProvider,
        IRoleCatalogService roleCatalogService,
        IAiHealthAndSettingsService aiSettingsService,
        ILogger<MainWindowViewModel> logger)
    {
        _runner = runner;
        _fileDialogService = fileDialogService;
        _userContextProvider = userContextProvider;
        _roleCatalogService = roleCatalogService;
        _aiSettingsService = aiSettingsService;
        _logger = logger;

        var currentSettings = _aiSettingsService.GetSettings();
        ollamaEndpointText = currentSettings.Endpoint;
        ollamaModelText = currentSettings.ChatModel;
        useOllamaEmbeddings = string.Equals(currentSettings.EmbeddingProvider, "Ollama", StringComparison.OrdinalIgnoreCase);
        ollamaEmbeddingModelText = currentSettings.EmbeddingModel;

        ApplySelectedRoleProfile(SelectedRoleProfile);
    }

    partial void OnSelectedRoleProfileChanged(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return;

        ApplySelectedRoleProfile(value);
        StatusMessage = $"Active role switched to: {value}";
    }

    [RelayCommand]
    private async Task AddCustomRoleAsync(CancellationToken cancellationToken)
    {
        var role = CustomRoleText.Trim();
        if (string.IsNullOrWhiteSpace(role))
            return;

        var existing = AvailableRoleProfiles.FirstOrDefault(r =>
            string.Equals(r, role, StringComparison.OrdinalIgnoreCase));

        if (existing is null)
        {
            AvailableRoleProfiles.Add(role);
            existing = role;
            await _roleCatalogService.SaveRolesAsync(AvailableRoleProfiles, cancellationToken);
        }

        SelectedRoleProfile = existing;
        CustomRoleText = string.Empty;
        StatusMessage = $"Active role set to: {existing}";
    }

    [RelayCommand]
    private void ClearChat()
    {
        ChatHistory.Clear();
        SelectedCitations.Clear();
        SelectedChatTurn = null;
        _currentConversationId = null;
        ErrorMessage = null;
        StatusMessage = "Conversation cleared.";
    }

    [RelayCommand]
    private void ToggleSettings()
    {
        if (!IsSettingsOpen)
        {
            var current = _aiSettingsService.GetSettings();
            OllamaEndpointText = current.Endpoint;
            OllamaModelText = current.ChatModel;
            UseOllamaEmbeddings = string.Equals(current.EmbeddingProvider, "Ollama", StringComparison.OrdinalIgnoreCase);
            OllamaEmbeddingModelText = current.EmbeddingModel;
            ErrorMessage = null;
        }

        IsSettingsOpen = !IsSettingsOpen;
    }

    [RelayCommand]
    private async Task SaveAiSettingsAsync(CancellationToken cancellationToken)
    {
        try
        {
            ErrorMessage = null;
            var previous = _aiSettingsService.GetSettings();
            var embedProvider = UseOllamaEmbeddings ? "Ollama" : "LocalDeterministic";
            var embeddingChanged =
                !string.Equals(previous.EmbeddingProvider, embedProvider, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(previous.EmbeddingModel, OllamaEmbeddingModelText?.Trim(), StringComparison.OrdinalIgnoreCase);

            await _aiSettingsService.UpdateOllamaSettingsAsync(
                OllamaEndpointText,
                OllamaModelText,
                cancellationToken,
                embedProvider,
                OllamaEmbeddingModelText);

            IsSettingsOpen = false;
            await CheckSystemHealthAsync(cancellationToken);

            if (embeddingChanged && IsSystemHealthy)
            {
                StatusMessage = "Embedding model changed. Re-indexing existing documents...";
                var sync = await _runner.SyncEmbeddingsWithActiveModelAsync(cancellationToken);
                StatusMessage = sync.MismatchedDocuments == 0
                    ? $"Saved settings ({OllamaModelText} @ {OllamaEndpointText})."
                    : $"Re-indexed {sync.ReindexedDocuments}/{sync.MismatchedDocuments} document(s) for {embedProvider} embeddings.";
                if (sync.FailedDocuments.Count > 0)
                    ErrorMessage = $"Some documents failed to re-index: {string.Join("; ", sync.FailedDocuments)}";
            }
            else
            {
                StatusMessage = $"Saved Ollama settings ({OllamaModelText} @ {OllamaEndpointText}).";
            }
        }
        catch (ArgumentException ex)
        {
            ErrorMessage = ex.Message;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save AI settings.");
            ErrorMessage = "Unable to save AI settings.";
        }
    }

    [RelayCommand]
    private async Task CheckSystemHealthAsync(CancellationToken cancellationToken)
    {
        SystemStatusText = "CHECKING...";
        SystemStatusDetails = "Checking Ollama connection and model availability...";

        var health = await _aiSettingsService.CheckHealthAsync(cancellationToken);
        IsSystemHealthy = health.IsHealthy;
        SystemStatusText = health.StatusLabel;
        SystemStatusDetails = health.Details;
    }

    partial void OnSelectedChatTurnChanged(ChatTurnViewModel? value)
    {
        if (value is null)
            return;

        UpdateDisplayedCitations(value.Citations);
    }

    [RelayCommand]
    private async Task LoadDocumentsAsync(CancellationToken cancellationToken)
    {
        if (IsBusy)
            return;

        try
        {
            IsBusy = true;
            ErrorMessage = null;
            StatusMessage = "Loading knowledge library...";

            var savedRoles = await _roleCatalogService.LoadRolesAsync(cancellationToken);
            foreach (var role in savedRoles)
            {
                if (!AvailableRoleProfiles.Any(r => string.Equals(r, role, StringComparison.OrdinalIgnoreCase)))
                    AvailableRoleProfiles.Add(role);
            }

            var docs = await _runner.ListDocumentsAsync(cancellationToken);
            Documents.Clear();
            foreach (var doc in docs)
                Documents.Add(doc);

            TotalChunkCount = docs.Sum(d => d.ChunkCount);
            StatusMessage = $"Loaded {Documents.Count} document(s).";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Document load cancelled.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load documents.");
            ErrorMessage = "Unable to load the document library. Please try again.";
            StatusMessage = "Error loading documents.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanRunGeneralOperation), IncludeCancelCommand = true)]
    private async Task UploadDocumentAsync(CancellationToken cancellationToken)
    {
        var filePaths = await _fileDialogService.PickDocumentFilesAsync(cancellationToken);
        if (filePaths.Count == 0)
            return;

        try
        {
            IsBusy = true;
            ErrorMessage = null;
            StatusMessage = filePaths.Count == 1
                ? $"Indexing '{System.IO.Path.GetFileName(filePaths[0])}'..."
                : $"Indexing {filePaths.Count} documents...";

            var roles = ParseRoles(NewDocumentAllowedRolesText);
            var result = await _runner.IngestDocumentsBatchAsync(
                new IngestDocumentsBatchCommand(filePaths, roles),
                cancellationToken);

            await ReloadDocumentsCoreAsync(cancellationToken);

            StatusMessage = BuildBatchStatusMessage(result);
            if (result.Failures.Count > 0)
            {
                var failedNames = string.Join(", ", result.Failures.Select(f => f.FileName));
                ErrorMessage = $"Failed to index {result.Failures.Count} file(s): {failedNames}";
            }
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Document indexing cancelled.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to ingest document(s).");
            ErrorMessage = "Unable to index the selected document(s). Verify the file format and try again.";
            StatusMessage = "Indexing failed.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanModifySelectedDocument))]
    private async Task ReindexSelectedDocumentAsync(CancellationToken cancellationToken)
    {
        if (SelectedDocument is null)
            return;

        try
        {
            IsBusy = true;
            ErrorMessage = null;
            StatusMessage = $"Re-indexing '{SelectedDocument.Title}'...";

            var result = await _runner.IngestDocumentAsync(
                new IngestDocumentCommand(
                    SelectedDocument.SourcePath,
                    SelectedDocument.AllowedRoles,
                    ForceReindex: true),
                cancellationToken);

            await ReloadDocumentsCoreAsync(cancellationToken);
            StatusMessage = $"Re-indexed '{result.Title}' ({result.ChunkCount} chunks).";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Re-indexing cancelled.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to re-index document {DocumentId}.", SelectedDocument.Id);
            ErrorMessage = "Unable to re-index the selected document.";
            StatusMessage = "Re-indexing failed.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanModifySelectedDocument))]
    private async Task DeleteSelectedDocumentAsync(CancellationToken cancellationToken)
    {
        if (SelectedDocument is null)
            return;

        var docId = SelectedDocument.Id;
        var title = SelectedDocument.Title;

        try
        {
            IsBusy = true;
            ErrorMessage = null;
            StatusMessage = $"Deleting '{title}'...";

            await _runner.DeleteDocumentAsync(new DeleteDocumentCommand(docId), cancellationToken);
            await ReloadDocumentsCoreAsync(cancellationToken);
            StatusMessage = $"Deleted '{title}'.";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Deletion cancelled.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete document {DocumentId}.", docId);
            ErrorMessage = "Unable to delete the selected document.";
            StatusMessage = "Deletion failed.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanAskQuestion), IncludeCancelCommand = true)]
    private async Task AskQuestionAsync(CancellationToken cancellationToken)
    {
        var question = QuestionText.Trim();
        if (string.IsNullOrWhiteSpace(question))
            return;

        try
        {
            IsBusy = true;
            ErrorMessage = null;
            StatusMessage = "Searching authorized documents and generating answer...";

            ChatHistory.Add(new ChatTurnViewModel("You", isUser: true, question));
            QuestionText = string.Empty;

            var assistantTurn = new ChatTurnViewModel(
                "Enterprise Assistant",
                isUser: false,
                string.Empty,
                [],
                "Generating...");

            ChatHistory.Add(assistantTurn);
            SelectedChatTurn = assistantTurn;

            var uiSync = SynchronizationContext.Current;
            var response = await _runner.AskQuestionStreamingAsync(
                new AskQuestionCommand(question, ConversationId: _currentConversationId),
                delta =>
                {
                    if (uiSync is not null)
                        uiSync.Post(_ => assistantTurn.AppendText(delta), null);
                    else
                        assistantTurn.AppendText(delta);

                    return Task.CompletedTask;
                },
                cancellationToken);

            _currentConversationId = response.ConversationId ?? _currentConversationId;

            assistantTurn.Text = response.Answer;
            assistantTurn.SetCitations(response.Citations);
            assistantTurn.MetadataLine = response.HasGroundedSources
                ? BuildResponseMetadataLine(response)
                : "No authorized sources matched";

            UpdateDisplayedCitations(response.Citations);

            StatusMessage = response.HasGroundedSources
                ? $"Answered with {response.Citations.Count} citation(s)."
                : "No relevant authorized sources found.";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Question cancelled.";
        }
        catch (System.Net.Http.HttpRequestException ex)
        {
            _logger.LogError(ex, "AI endpoint request failed.");
            ErrorMessage = "Unable to reach the configured AI endpoint. Verify Ollama is running and the model is available.";
            StatusMessage = "AI endpoint unreachable.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to answer question.");
            ErrorMessage = "Unable to generate an answer right now. Please try again.";
            StatusMessage = "Query failed.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanRunGeneralOperation() => !IsBusy;

    private bool CanModifySelectedDocument() => !IsBusy && SelectedDocument is not null;

    private bool CanAskQuestion() => !IsBusy && !string.IsNullOrWhiteSpace(QuestionText);

    private async Task ReloadDocumentsCoreAsync(CancellationToken cancellationToken)
    {
        var docs = await _runner.ListDocumentsAsync(cancellationToken);
        Documents.Clear();
        foreach (var doc in docs)
            Documents.Add(doc);

        TotalChunkCount = docs.Sum(d => d.ChunkCount);
    }

    private void UpdateDisplayedCitations(IReadOnlyList<CitationDto> citations)
    {
        SelectedCitations.Clear();
        foreach (var citation in citations)
            SelectedCitations.Add(citation);
    }

    private void ApplySelectedRoleProfile(string role)
    {
        var roles = string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase)
            ? new[] { "Admin", "Student", "HR", "Finance", "Engineering", "Employee" }
            : new[] { role };

        _userContextProvider.SetCurrentUser(new UserContext(
            $"desktop-{role.ToLowerInvariant()}",
            $"{role} User",
            roles));
    }

    private static string[] ParseRoles(string rolesText) =>
        string.IsNullOrWhiteSpace(rolesText)
            ? []
            : rolesText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string BuildBatchStatusMessage(IngestDocumentsBatchResult result)
    {
        var parts = new List<string>();
        if (result.IndexedCount > 0)
            parts.Add($"Indexed {result.IndexedCount} document(s) ({result.TotalChunksIndexed} chunks)");
        if (result.SkippedUnchangedCount > 0)
            parts.Add($"skipped {result.SkippedUnchangedCount} unchanged");
        if (result.Failures.Count > 0)
            parts.Add($"{result.Failures.Count} failed");

        return parts.Count == 0
            ? "No documents processed."
            : string.Join(", ", parts) + ".";
    }

    private static string BuildResponseMetadataLine(AskQuestionResponseDto response)
    {
        var parts = new List<string>
        {
            $"Model: {response.ModelId}",
            $"Sources: {response.Citations.Count}"
        };

        if (response.PromptTokens.HasValue || response.CompletionTokens.HasValue)
        {
            var prompt = response.PromptTokens ?? 0;
            var completion = response.CompletionTokens ?? 0;
            var total = prompt + completion;
            parts.Add($"Tokens: {total} ({prompt} in / {completion} out)");
        }

        if (response.LatencyMs.HasValue)
        {
            var latency = response.LatencyMs.Value >= 1000
                ? $"{response.LatencyMs.Value / 1000.0:F2} s"
                : $"{response.LatencyMs.Value} ms";
            parts.Add($"Latency: {latency}");
        }

        return string.Join(" | ", parts);
    }
}
