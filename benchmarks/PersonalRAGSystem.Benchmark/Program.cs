using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PersonalRAGSystem.Application;
using PersonalRAGSystem.Application.Abstractions.AI;
using PersonalRAGSystem.Application.Abstractions.Ingestion;
using PersonalRAGSystem.Application.Abstractions.Security;
using PersonalRAGSystem.Application.Features.Chat.Commands;
using PersonalRAGSystem.Application.Features.Chat.Dtos;
using PersonalRAGSystem.Application.Features.Documents.Commands;
using PersonalRAGSystem.Domain.ValueObjects;
using PersonalRAGSystem.Infrastructure;
using PersonalRAGSystem.Infrastructure.Ingestion;

if (args.Length >= 2 && string.Equals(args[0], "--inspect", StringComparison.OrdinalIgnoreCase))
{
    await InspectFolderAsync(args[1]);
    return;
}

var pdfPath = GetArg(args, "--pdf")
    ?? throw new ArgumentException("Usage: --pdf <path> [--provider Ollama|LocalDeterministic] [--endpoint http://localhost:11434] [--model qwen3.5:4b] [--out BENCHMARK.md]");
var provider = GetArg(args, "--provider") ?? "Ollama";
var endpoint = GetArg(args, "--endpoint") ?? "http://localhost:11434";
var chatModel = GetArg(args, "--model") ?? "qwen3.5:4b";
var embeddingProvider = GetArg(args, "--embedding-provider") ?? "LocalDeterministic";
var embeddingModel = GetArg(args, "--embedding-model") ?? "nomic-embed-text";
var minScore = double.TryParse(GetArg(args, "--min-score"), CultureInfo.InvariantCulture, out var parsedMin)
    ? parsedMin
    : (string.Equals(embeddingProvider, "Ollama", StringComparison.OrdinalIgnoreCase) ? 0.28 : 0.20);
var outMarkdown = GetArg(args, "--out") ?? "BENCHMARK.md";
var sourceUrl = GetArg(args, "--source-url") ?? "https://huggingface.co/datasets/ajverse/ML-PDFs-RAG";

if (!File.Exists(pdfPath))
    throw new FileNotFoundException("Benchmark PDF not found.", pdfPath);

var dbPath = Path.Combine(Path.GetTempPath(), $"personalrag_bench_{Guid.NewGuid():N}.db");

try
{
    var config = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Storage:ConnectionString"] = $"Data Source={dbPath}",
            ["Ai:Provider"] = provider,
            ["Ai:EmbeddingProvider"] = embeddingProvider,
            ["Ai:EmbeddingModel"] = embeddingModel,
            ["Ai:Endpoint"] = endpoint,
            ["Ai:ChatModel"] = chatModel,
            ["Ai:RequestTimeoutSeconds"] = "120",
            ["Retrieval:MinimumRelevanceThreshold"] = minScore.ToString(CultureInfo.InvariantCulture)
        })
        .Build();

    var services = new ServiceCollection();
    services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));
    services.AddApplication();
    services.AddInfrastructure(config);

    await using var sp = services.BuildServiceProvider();
    await sp.InitializeDatabaseAsync();

    var healthService = sp.GetRequiredService<IAiHealthAndSettingsService>();
    if (string.Equals(provider, "Ollama", StringComparison.OrdinalIgnoreCase))
    {
        await healthService.UpdateOllamaSettingsAsync(endpoint, chatModel, CancellationToken.None, embeddingProvider, embeddingModel);
    }
    var health = await healthService.CheckHealthAsync(CancellationToken.None);

    if ((string.Equals(provider, "Ollama", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(embeddingProvider, "Ollama", StringComparison.OrdinalIgnoreCase)) && !health.IsHealthy)
    {
        Console.WriteLine($"[WARN] Ollama check returned '{health.StatusLabel}' ({health.Details}). Switching to LocalDeterministic for benchmark run.");
        provider = "LocalDeterministic";
        embeddingProvider = "LocalDeterministic";
        await sp.DisposeAsync();

        var fallbackConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Storage:ConnectionString"] = $"Data Source={dbPath}",
                ["Ai:Provider"] = "LocalDeterministic",
                ["Ai:EmbeddingProvider"] = "LocalDeterministic"
            })
            .Build();

        var fallbackServices = new ServiceCollection();
        fallbackServices.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));
        fallbackServices.AddApplication();
        fallbackServices.AddInfrastructure(fallbackConfig);

        await using var fallbackSp = fallbackServices.BuildServiceProvider();
        await fallbackSp.InitializeDatabaseAsync();
        await fallbackSp.GetRequiredService<IAiHealthAndSettingsService>()
            .UpdateOllamaSettingsAsync(endpoint, chatModel, CancellationToken.None, "LocalDeterministic", embeddingModel);
        await RunBenchmarkAsync(fallbackSp, pdfPath, dbPath, provider, chatModel, embeddingProvider, embeddingModel, minScore, sourceUrl, outMarkdown);
        return;
    }

    await RunBenchmarkAsync(sp, pdfPath, dbPath, provider, chatModel, embeddingProvider, embeddingModel, minScore, sourceUrl, outMarkdown);
}
finally
{
    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    try
    {
        if (File.Exists(dbPath))
            File.Delete(dbPath);
    }
    catch
    {
        // Best-effort cleanup of temp SQLite file.
    }
}

static async Task InspectFolderAsync(string folder)
{
    var extractor = new PdfTextExtractor();
    foreach (var file in Directory.GetFiles(folder, "*.pdf").OrderBy(f => f))
    {
        var extracted = await extractor.ExtractAsync(file, CancellationToken.None);
        var chars = extracted.Segments.Sum(s => s.Text.Length);
        Console.WriteLine($"{Path.GetFileName(file)} | Pages={extracted.Segments.Count} | Chars={chars:N0} | Title={extracted.Title}");
    }
}

static async Task RunBenchmarkAsync(
    IServiceProvider sp,
    string pdfPath,
    string dbPath,
    string provider,
    string chatModel,
    string embeddingProvider,
    string embeddingModel,
    double minScore,
    string sourceUrl,
    string outMarkdown)
{
    var fileInfo = new FileInfo(pdfPath);
    Console.WriteLine($"=== PersonalRAGSystem Benchmark ===");
    Console.WriteLine($"PDF: {fileInfo.Name} ({fileInfo.Length / 1024.0 / 1024.0:F2} MB)");
    Console.WriteLine($"Provider: {provider} | Chat Model: {chatModel} | Embeddings: {embeddingProvider} ({embeddingModel})");

    // Stage 1: PDF Extraction
    var extractor = sp.GetRequiredService<IEnumerable<ITextExtractor>>().First(e => e.CanExtract(pdfPath));
    var swExtract = Stopwatch.StartNew();
    var extracted = await extractor.ExtractAsync(pdfPath, CancellationToken.None);
    swExtract.Stop();
    var totalChars = extracted.Segments.Sum(s => s.Text.Length);
    Console.WriteLine($"[1/5] Extraction: {extracted.Segments.Count} pages, {totalChars:N0} chars in {swExtract.ElapsedMilliseconds} ms");

    // Stage 2: Chunking
    var chunker = sp.GetRequiredService<IDocumentChunker>();
    var swChunk = Stopwatch.StartNew();
    var chunks = chunker.Chunk(Guid.NewGuid(), extracted.Segments, ChunkingOptions.Default);
    swChunk.Stop();
    var avgChunkChars = chunks.Count > 0 ? chunks.Average(c => c.Content.Length) : 0;
    Console.WriteLine($"[2/5] Chunking: {chunks.Count} chunks (avg {avgChunkChars:F0} chars) in {swChunk.ElapsedMilliseconds} ms");

    // Stage 3: Embedding Generation
    var embeddingService = sp.GetRequiredService<IEmbeddingService>();
    var swEmbed = Stopwatch.StartNew();
    var embeddings = await embeddingService.GenerateEmbeddingsAsync(
        chunks.Select(c => c.Content).ToArray(),
        CancellationToken.None);
    swEmbed.Stop();
    var chunksPerSec = swEmbed.Elapsed.TotalSeconds > 0 ? chunks.Count / swEmbed.Elapsed.TotalSeconds : chunks.Count;
    Console.WriteLine($"[3/5] Embeddings: {embeddings.Count} vectors in {swEmbed.ElapsedMilliseconds} ms ({chunksPerSec:F1} chunks/sec)");

    // Stage 4: Full End-to-End Ingestion (Extract + Chunk + Embed + SQLite + VectorStore)
    var swIngest = Stopwatch.StartNew();
    IngestDocumentResult ingestResult;
    await using (var scope = sp.CreateAsyncScope())
    {
        var ingestUseCase = scope.ServiceProvider.GetRequiredService<IngestDocumentUseCase>();
        ingestResult = await ingestUseCase.ExecuteAsync(
            new IngestDocumentCommand(pdfPath, ["Student"]),
            CancellationToken.None);
    }
    swIngest.Stop();
    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    var dbBytes = File.Exists(dbPath) ? new FileInfo(dbPath).Length : 0;
    var walPath = dbPath + "-wal";
    if (File.Exists(walPath))
        dbBytes += new FileInfo(walPath).Length;
    var dbSizeMb = dbBytes / 1024.0 / 1024.0;
    Console.WriteLine($"[4/5] Full Ingestion: {ingestResult.ChunkCount} chunks persisted in {swIngest.ElapsedMilliseconds} ms (DB={dbSizeMb:F2} MB)");

    // Stage 5: Query Benchmark (In-domain queries + Negative control + Access Control)
    var userContext = sp.GetRequiredService<IUserContextProvider>();
    userContext.SetCurrentUser(new UserContext("bench-student", "Benchmark Student", ["Student"]));

    var queries = BuildBenchmarkQueries(extracted);
    var queryMetrics = new List<QueryBenchmarkRow>();

    foreach (var (category, question) in queries)
    {
        if (category == "Unauthorized Role Check")
            userContext.SetCurrentUser(new UserContext("bench-guest", "Unauthorized Guest", ["Guest"]));
        else
            userContext.SetCurrentUser(new UserContext("bench-student", "Benchmark Student", ["Student"]));

        var swQuery = Stopwatch.StartNew();
        AskQuestionResponseDto response;
        await using (var scope = sp.CreateAsyncScope())
        {
            var askUseCase = scope.ServiceProvider.GetRequiredService<AskQuestionUseCase>();
            response = await askUseCase.ExecuteAsync(new AskQuestionCommand(question, MinimumScore: minScore), CancellationToken.None);
        }
        swQuery.Stop();

        var topScore = response.Citations.Count > 0 ? response.Citations[0].RelevanceScore : 0.0;
        var totalTokens = (response.PromptTokens ?? 0) + (response.CompletionTokens ?? 0);

        queryMetrics.Add(new QueryBenchmarkRow(
            category,
            question,
            swQuery.ElapsedMilliseconds,
            response.LatencyMs ?? 0,
            response.Citations.Count,
            topScore,
            totalTokens,
            response.HasGroundedSources,
            Truncate(response.Answer.Replace("\r", " ").Replace("\n", " "), 120)));

        Console.WriteLine($"[5/5] {category}: {swQuery.ElapsedMilliseconds} ms | Citations={response.Citations.Count} | TopScore={topScore:F2} | Grounded={response.HasGroundedSources}");
    }

    var embeddingDims = embeddings.Count > 0 ? embeddings[0].Length : 0;
    var peakMemMb = Process.GetCurrentProcess().PeakWorkingSet64 / 1024.0 / 1024.0;
    var report = BuildMarkdownReport(
        fileInfo,
        extracted,
        sourceUrl,
        provider,
        chatModel,
        embeddingProvider,
        embeddingModel,
        embeddingDims,
        swExtract.ElapsedMilliseconds,
        swChunk.ElapsedMilliseconds,
        swEmbed.ElapsedMilliseconds,
        swIngest.ElapsedMilliseconds,
        chunks.Count,
        avgChunkChars,
        chunksPerSec,
        dbSizeMb,
        peakMemMb,
        queryMetrics);

    await File.WriteAllTextAsync(outMarkdown, report, Encoding.UTF8);
    Console.WriteLine($"Benchmark report written to: {Path.GetFullPath(outMarkdown)}");
}

static List<(string Category, string Question)> BuildBenchmarkQueries(ExtractedDocument extracted)
{
    var list = new List<(string, string)>();

    // Extract representative topic keywords from early, middle, and late pages so queries work on any PDF.
    var sampleIndices = new[]
    {
        0,
        Math.Max(0, extracted.Segments.Count / 3),
        Math.Max(0, (extracted.Segments.Count * 2) / 3)
    }.Distinct().ToArray();

    foreach (var idx in sampleIndices)
    {
        var seg = extracted.Segments[idx];
        var keywords = seg.Text
            .Split([' ', '\r', '\n', '\t', '.', ',', ';', ':', '(', ')'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 6 && w.All(char.IsLetter))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .ToArray();

        var topic = keywords.Length > 0 ? string.Join(" ", keywords) : $"page {seg.PageNumber}";
        list.Add(($"In-Document (p.{seg.PageNumber ?? (idx + 1)})", $"Explain {topic} based on the document."));
    }

    list.Add(("Negative Control (Out-of-Scope)", "What is the WiFi password for the Mars habitat cafeteria?"));
    list.Add(("Unauthorized Role Check", "Summarize the main concepts covered in this document."));
    return list;
}

static string BuildMarkdownReport(
    FileInfo fileInfo,
    ExtractedDocument extracted,
    string sourceUrl,
    string provider,
    string chatModel,
    string embeddingProvider,
    string embeddingModel,
    int embeddingDims,
    long extractMs,
    long chunkMs,
    long embedMs,
    long totalIngestMs,
    int chunkCount,
    double avgChunkChars,
    double chunksPerSec,
    double dbSizeMb,
    double peakMemMb,
    List<QueryBenchmarkRow> queryRows)
{
    var sb = new StringBuilder();
    sb.AppendLine("# Personal RAG System — Performance Benchmark Report");
    sb.AppendLine();
    sb.AppendLine($"> **Captured:** {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss} UTC  ");
    sb.AppendLine($"> **Environment:** {RuntimeInformation.OSDescription} | {RuntimeInformation.ProcessArchitecture} | .NET {Environment.Version}");
    sb.AppendLine();
    sb.AppendLine("---");
    sb.AppendLine();
    sb.AppendLine("## 1. Benchmark Dataset");
    sb.AppendLine();
    sb.AppendLine($"| Metric | Value |");
    sb.AppendLine($"| :--- | :--- |");
    sb.AppendLine($"| **Source Repository** | {sourceUrl} |");
    sb.AppendLine($"| **PDF File** | `{fileInfo.Name}` |");
    sb.AppendLine($"| **File Size** | {fileInfo.Length / 1024.0 / 1024.0:F2} MB |");
    sb.AppendLine($"| **Extracted Pages** | {extracted.Segments.Count} pages |");
    sb.AppendLine($"| **Extracted Characters** | {extracted.Segments.Sum(s => s.Text.Length):N0} chars |");
    var embeddingSummary = string.Equals(embeddingProvider, "LocalDeterministic", StringComparison.OrdinalIgnoreCase)
        ? $"`LocalDeterministic` ({embeddingDims}-dim normalized feature hash)"
        : $"`{embeddingProvider}` (`{embeddingModel}`, {embeddingDims}-dim)";
    sb.AppendLine($"| **AI Chat Provider** | `{provider}` (`{chatModel}`) |");
    sb.AppendLine($"| **Embedding Provider** | {embeddingSummary} |");
    sb.AppendLine();
    sb.AppendLine("## 2. Ingestion & Indexing Performance");
    sb.AppendLine();
    sb.AppendLine("| Pipeline Stage | Duration (ms) | Throughput / Output |");
    sb.AppendLine("| :--- | ---: | :--- |");
    sb.AppendLine($"| **PDF Text Extraction (`PdfPig`)** | {extractMs:N0} | {extracted.Segments.Count} pages ({(extractMs > 0 ? extracted.Segments.Count * 1000.0 / extractMs : 0):F1} pages/sec) |");
    sb.AppendLine($"| **Sliding-Window Chunking** | {chunkMs:N0} | {chunkCount:N0} chunks (avg {avgChunkChars:F0} chars/chunk) |");
    sb.AppendLine($"| **Embedding Generation** | {embedMs:N0} | {chunksPerSec:F1} chunks/sec |");
    sb.AppendLine($"| **End-to-End Ingestion (incl. SQLite + VectorStore)** | {totalIngestMs:N0} | {dbSizeMb:F2} MB SQLite DB |");
    sb.AppendLine($"| **Peak Process Memory (Working Set)** | — | {peakMemMb:F1} MB |");
    sb.AppendLine();
    sb.AppendLine("## 3. Query, Retrieval & Grounding Benchmark");
    sb.AppendLine();
    sb.AppendLine("| Scenario | Total Latency (ms) | LLM Latency (ms) | Citations | Top Score | Tokens | Grounded | Answer Preview |");
    sb.AppendLine("| :--- | ---: | ---: | ---: | ---: | ---: | :---: | :--- |");

    foreach (var r in queryRows)
    {
        var grounded = r.HasGroundedSources ? "Yes" : "No (Refused)";
        sb.AppendLine($"| {r.Category} | {r.TotalMs:N0} | {r.LlmMs:N0} | {r.CitationCount} | {r.TopScore:F2} | {r.TotalTokens:N0} | {grounded} | {r.AnswerPreview} |");
    }

    sb.AppendLine();
    sb.AppendLine("## 4. How to Reproduce");
    sb.AppendLine();
    sb.AppendLine("```powershell");
    sb.AppendLine("./benchmarks/Run-RagBenchmark.ps1");
    sb.AppendLine("```");
    return sb.ToString();
}

static string Truncate(string s, int max) =>
    s.Length <= max ? s : string.Concat(s.AsSpan(0, max - 3), "...");

static string? GetArg(string[] args, string name)
{
    for (var i = 0; i < args.Length - 1; i++)
    {
        if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            return args[i + 1];
    }

    return null;
}

internal sealed record QueryBenchmarkRow(
    string Category,
    string Question,
    long TotalMs,
    long LlmMs,
    int CitationCount,
    double TopScore,
    int TotalTokens,
    bool HasGroundedSources,
    string AnswerPreview);
