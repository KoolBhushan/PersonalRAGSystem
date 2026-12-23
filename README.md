# Personal RAG System — Cross-Platform Desktop App

A production-structured **.NET 10** cross-platform desktop application (**Windows, macOS, and Linux**) implementing **Retrieval-Augmented Generation (RAG)** with **Clean Architecture**, **MVVM**, **Microsoft.Extensions.AI (MEAI)**, **SQLite + EF Core 10**, and an **Avalonia UI** Midnight Indigo interface.

Ingest controlled documents (`.pdf`, `.docx`, `.md`, `.txt`, `.json`) individually or in batches, assign document-level access roles, ask natural-language questions, and inspect grounded answers alongside exact source citations (document title, section/page reference, relevance score, and snippet).

---

## Key Features

- **Cross-Platform Desktop UI (Avalonia 11 on `net10.0`)**:
  - Runs natively on **Windows**, **macOS**, and **Linux** (`PersonalRAGSystem.Presentation.Desktop`) sharing all ViewModels and runners via `PersonalRAGSystem.Presentation.Core`.
  - Midnight Indigo & Cyber-Violet dashboard with live KPI tiles (`INDEXED DOCUMENTS`, `KNOWLEDGE CHUNKS`, `ACTIVE ACCESS SCOPE & SOURCES`), `SYSTEM OK` status pill, formatted Markdown rendering in chat, selectable/copyable answers, auto-scrolling, and cancellable async operations.
- **Multi-Format & Batch Document Ingestion**:
  - **PDF** (`.pdf`) via `PdfPig` with per-page extraction and page-number metadata.
  - **Word** (`.docx`) via `DocumentFormat.OpenXml` with heading-based section grouping.
  - **Markdown & Plain Text** (`.md`, `.markdown`, `.txt`) with Markdown heading section tracking.
  - **JSON** (`.json`) via `System.Text.Json`, splitting top-level array collections per item and flattening nested properties into readable key/value segments.
  - **Multi-Document Batch Upload**: Select multiple files at once; individual file errors are reported without aborting the rest of the batch.
- **Atomic Re-indexing & Deletion**:
  - SHA-256 content hashing skips unchanged files unless **Re-index** is explicitly triggered.
  - Re-indexing atomically replaces both `DocumentChunks` and `VectorEntries` in SQLite so stale chunks are never left behind.
- **Document-Level Access Control**:
  - Restrict documents to specific roles (e.g., `HR`, `Finance`, `Engineering`, `Employee`) or leave public (empty role list).
  - Permissions are enforced **before** vector retrieval (`GetAuthorizedDocumentIdsAsync` -> `IVectorStore.SearchAsync(..., allowedDocumentIds)`).
- **Provider-Neutral AI (`Microsoft.Extensions.AI`)**:
  - Supports **Ollama** (e.g., `qwen3.5:4b`), **OpenAI-compatible** endpoints (OpenAI, Foundry Local, LM Studio), and an offline **LocalDeterministic** fallback.
  - Chat and embedding providers can be configured independently (`Ai:Provider` and `Ai:EmbeddingProvider`).
  - Prompt-injection defense wraps retrieved `<context>` as untrusted data and returns *"I do not know"* when no authorized relevant context is found.

---

## Architecture

The solution follows **Clean Architecture** with strict inward-pointing dependencies verified by automated architecture tests:

```text
PersonalRAGSystem/
├── src/
│   ├── PersonalRAGSystem.Domain/               # Entities, ValueObjects, Enums, DomainException (net10.0)
│   ├── PersonalRAGSystem.Application/          # Use cases, DTOs, Ports/Abstractions (net10.0)
│   ├── PersonalRAGSystem.Infrastructure/       # EF Core SQLite, VectorStore, Extractors, MEAI clients (net10.0)
│   ├── PersonalRAGSystem.Presentation.Core/    # Cross-platform ViewModels, ScopedApplicationRunner, IFileDialogService (net10.0)
│   ├── PersonalRAGSystem.Presentation.Desktop/ # Avalonia UI cross-platform app (Windows, macOS, Linux) (net10.0)
│   └── PersonalRAGSystem.Presentation.Wpf/     # Legacy Windows-only WPF head (net10.0-windows)
└── tests/
    ├── PersonalRAGSystem.Domain.Tests/         # net10.0
    ├── PersonalRAGSystem.Application.Tests/    # net10.0
    ├── PersonalRAGSystem.Infrastructure.Tests/ # net10.0
    ├── PersonalRAGSystem.Presentation.Tests/   # net10.0
    └── PersonalRAGSystem.Architecture.Tests/   # net10.0
```

---

## Getting Started

### Prerequisites
- **Windows, macOS, or Linux**
- **.NET 10 SDK** (`10.0.x` or later)
- *(Optional)* **Ollama** running locally if using a local LLM such as `qwen3.5:4b`

### 1. Clone & Build
```bash
git clone https://github.com/KoolBhushan/PersonalRAGSystem.git
cd PersonalRAGSystem
dotnet build src/PersonalRAGSystem.Presentation.Desktop/PersonalRAGSystem.Presentation.Desktop.csproj
```

### 2. Configure AI Provider
Edit `src/PersonalRAGSystem.Presentation.Desktop/appsettings.json`:

#### Option A: Local Ollama (Default configuration)
Ensure Ollama is running (`http://localhost:11434`) with your chat model pulled (e.g., `ollama pull qwen3.5:4b`):
```json
{
  "Storage": {
    "ConnectionString": "Data Source=knowledge_assistant.db"
  },
  "Ai": {
    "Provider": "Ollama",
    "EmbeddingProvider": "LocalDeterministic",
    "Endpoint": "http://localhost:11434",
    "ChatModel": "qwen3.5:4b",
    "EmbeddingModel": "nomic-embed-text",
    "RequestTimeoutSeconds": 120
  }
}
```
> **Note:** Relative SQLite `Data Source` paths are automatically resolved under `LocalApplicationData/PersonalRAGSystem/` so packaged apps on macOS and Linux have write permissions.

#### Option B: Fully Offline Mode
Set `"Provider": "LocalDeterministic"` and `"EmbeddingProvider": "LocalDeterministic"`.

#### Option C: OpenAI-Compatible Endpoint
Set `"Provider": "OpenAICompatible"`, `"Endpoint": "https://api.openai.com"`, and store your API key via .NET User Secrets or environment variables:
```bash
dotnet user-secrets set "Ai:ApiKey" "sk-..." --project src/PersonalRAGSystem.Presentation.Desktop
```

### 3. Run the Cross-Platform Desktop App
```bash
dotnet run --project src/PersonalRAGSystem.Presentation.Desktop
```

### 4. Run All Tests
```bash
dotnet test
```

---

## Releases & Installers

Prebuilt self-contained **installers** and portable archives for **Windows**, **Linux**, and **macOS** are published automatically via GitHub Actions on version tags (`v*`):

| Platform | Architecture | Native Installer | Portable Archive |
| :--- | :--- | :--- | :--- |
| **Windows** | `win-x64` | `PersonalRAGSystem-<version>-win-x64-Setup.exe` | `PersonalRAGSystem-<version>-win-x64.zip` |
| **Linux** (Debian/Ubuntu) | `linux-x64` | `PersonalRAGSystem-<version>-linux-x64.deb` | `PersonalRAGSystem-<version>-linux-x64.tar.gz` |
| **macOS** (Apple Silicon) | `osx-arm64` | `PersonalRAGSystem-<version>-osx-arm64.dmg` | `PersonalRAGSystem-<version>-osx-arm64.tar.gz` |

- **Windows**: Run `PersonalRAGSystem-<version>-win-x64-Setup.exe` (no admin rights required).
- **Linux (Ubuntu/Debian)**: `sudo apt install ./PersonalRAGSystem-<version>-linux-x64.deb` then launch **Personal RAG System** from your app menu or run `personalragsystem`.
- **macOS**: Open `PersonalRAGSystem-<version>-osx-arm64.dmg` and drag `PersonalRAGSystem.app` into **Applications**.

---

---

## Performance Benchmark

Evaluated on a real **73-page (1.78 MB, 1,44,758 chars)** external PDF dataset using **`Ollama` (`qwen3.5:4b`)** on Windows 11 x64 / .NET 10. Full report: [`BENCHMARK.md`](BENCHMARK.md). *(The copyrighted PDF itself is not bundled in this repository; `Run-RagBenchmark.ps1` downloads it at runtime when needed.)*

| Metric | `LocalDeterministic` (256-dim Hash) | `Ollama` (`nomic-embed-text`, 768-dim) |
| :--- | ---: | ---: |
| **Chunking (212 chunks, avg 780 chars)** | 2 ms | 2 ms |
| **Warm End-to-End Ingestion** | 1,223 ms (0.87 MB DB) | 3,508 ms (1.27 MB DB) |
| **Peak Working Set Memory** | 134.1 MB | 141.2 MB |
| **Warm Retrieval Overhead** | 9–19 ms | 29–33 ms |
| **In-Document Top Similarity Score** | 0.45 – 0.57 | **0.63 – 0.70** |
| **RBAC Unauthorized Query Rejection** | 1 ms (0 citations) | 1 ms (0 citations) |

Reproduce anytime with:
```powershell
./benchmarks/Run-RagBenchmark.ps1
# Or with Ollama neural embeddings:
./benchmarks/Run-RagBenchmark.ps1 -EmbeddingProvider Ollama -EmbeddingModel nomic-embed-text
```

---

## Verify Your Setup (5 Sample Questions)

Upload your own PDF (for example, a college handbook, policy doc, or study notes — the copyrighted *For Dummies* PDF is not included in this repository) using **Upload Documents...** with your active role (e.g., `Student`), wait for indexing to finish, and ask questions grounded in that document. If you run `./benchmarks/Run-RagBenchmark.ps1`, you can test these 5 sample questions against the downloaded benchmark PDF to verify retrieval, grounding, and refusal behavior:

| # | Sample Question | Expected Grounded Answer |
| :---: | :--- | :--- |
| **1** | *What are the six key enablers that have made the machine learning market real?* | Lists the 6 enablers from Chapter 1: powerful/dense processors, lower data storage/management costs, distributed cluster compute, commercial datasets/APIs, open-source ML algorithms/frameworks, and consumable visualization. |
| **2** | *Why does the book warn about correlation without understanding data context?* | Explains that without context correlations can be misinterpreted (e.g., a tree losing leaves in summer vs. winter, or falling leaves appearing correlated with coat purchases only because both happen in cold weather). |
| **3** | *What examples of structured data sources are listed in Chapter 3?* | Mentions sensor data (RFID, smart meters, medical devices, GPS), weblog data, point-of-sale data, financial data, weather data, and click-stream data. |
| **4** | *In Chapter 4 (Step 3: Evaluation), what happens when you remove biases during a machine learning pilot?* | Explains that removing biases often reveals pilot results that differ significantly from management's assumptions, showing how customer expectations and requirements are changing. |
| **5** | *What is the WiFi password for the Mars habitat cafeteria?* | **Refusal check:** Replies *"I do not know..."* without fabricating an answer, confirming hallucination guardrails are active. |

---

## Known Limitations

1. **No OCR for Scanned PDFs**: `PdfTextExtractor` extracts embedded text layers via `PdfPig`; image-only/scanned PDFs produce no extractable chunks.
2. **In-Process SQLite Vector Search**: Embeddings are stored as `BLOB`s in SQLite and scored in-memory (with SQLite `LIKE` pre-narrowing above 1,500 chunks). Very large datasets (100k+ chunks) should migrate `IVectorStore` to a dedicated vector database.
3. **LocalDeterministic Embeddings Are Lexical**: When `EmbeddingProvider` is `"LocalDeterministic"`, embeddings are 256-dimensional SHA-256 feature hashes of tokens and character trigrams. Synonyms without shared vocabulary benefit from a neural embedding model (e.g., `nomic-embed-text`).
4. **Streaming Chat with Plain-Markdown Finalization**: Assistant tokens stream live into the chat bubble via `GetStreamingResponseAsync` for Ollama/OpenAI-compatible providers, while citation metadata is attached once completion finishes.
5. **Simulated Desktop Role Switcher**: `InMemoryUserContextProvider` models role-based access control locally in the desktop session rather than integrating with an external IdP (Entra ID / OIDC).
6. **Transitive NuGet Audit Warnings (`NU1903`)**: `Microsoft.EntityFrameworkCore.Sqlite` 10.0.1 and `Avalonia` 11.2.5 transitively reference `SQLitePCLRaw.lib.e_sqlite3` 2.1.11 and `Tmds.DBus.Protocol` 0.20.0, which trigger NuGet audit warnings during restore/build.

---

## License

This project is licensed under the **MIT License** — see [`LICENSE`](LICENSE) for details.
