# Cross-Platform Migration Plan — Enterprise Knowledge Assistant (RAG)

## 1. Executive Summary & Current Portability Audit

Because **Enterprise Knowledge Assistant** is built on **.NET 10 Clean Architecture**, all business logic, RAG orchestration, SQLite persistence, document extractors, and `Microsoft.Extensions.AI` integrations are **already 100% cross-platform** (`net10.0`). Only the WPF presentation shell and two test projects that reference it are currently tied to Windows (`net10.0-windows`).

### 1.1 Project-by-Project Audit

| Project | Current TFM | Cross-Platform Ready? | Notes / Coupling |
| :--- | :--- | :--- | :--- |
| `PersonalRAGSystem.Domain` | `net10.0` | **Yes** | Pure C# domain model, zero external dependencies. |
| `PersonalRAGSystem.Application` | `net10.0` | **Yes** | Depends only on `Domain` and `Microsoft.Extensions.DependencyInjection.Abstractions`. |
| `PersonalRAGSystem.Infrastructure` | `net10.0` | **Yes** | `EF Core Sqlite`, `PdfPig`, `DocumentFormat.OpenXml`, `Microsoft.Extensions.AI`, `Microsoft.Extensions.Http` all support Windows, macOS, and Linux. |
| `PersonalRAGSystem.Presentation.Wpf` | `net10.0-windows` | **No** | Coupled to WPF (`UseWPF=true`), `WPF-UI 4.3.0`, `System.Windows.*`, and `Microsoft.Win32.OpenFileDialog`. |
| `PersonalRAGSystem.Domain.Tests` | `net10.0` | **Yes** | Cross-platform xUnit tests. |
| `PersonalRAGSystem.Application.Tests` | `net10.0` | **Yes** | Cross-platform xUnit tests. |
| `PersonalRAGSystem.Infrastructure.Tests` | `net10.0` | **Yes** | Cross-platform xUnit + in-memory SQLite tests. |
| `PersonalRAGSystem.Architecture.Tests` | `net10.0-windows` | **Partial** | Only targets `net10.0-windows` because it references `Presentation.Wpf`. |
| `PersonalRAGSystem.Presentation.Tests` | `net10.0-windows` | **Partial** | `MainWindowViewModelTests` and `DarkThemeContrastTests` are portable; `MarkdownTextBehaviorTests` uses `System.Windows.Controls.TextBlock` and `ApartmentState.STA`. |

### 1.2 Windows-Only APIs Identified in Codebase
- **`src/PersonalRAGSystem.Presentation.Wpf/`**:
  - `PersonalRAGSystem.Presentation.Wpf.csproj`: `<TargetFramework>net10.0-windows</TargetFramework>`, `<UseWPF>true</UseWPF>`, `WPF-UI` (`4.3.0`).
  - `App.xaml` / `App.xaml.cs`: `System.Windows.Application`, `System.Windows.Media.Color`, `Wpf.Ui.Appearance.ApplicationAccentColorManager`.
  - `MainWindow.xaml` / `MainWindow.xaml.cs`: `Wpf.Ui.Controls.FluentWindow`, `ui:TitleBar`, `ui:Card`, `ui:TextBox`, `ui:Button`, `ui:SymbolIcon`, `ui:ProgressRing`.
  - `Services/WpfFileDialogService.cs`: `Microsoft.Win32.OpenFileDialog`.
  - `Behaviors/MarkdownTextBehavior.cs`: `System.Windows.Controls.TextBlock`, `System.Windows.Documents.Run`, `System.Windows.Media.Brush`.
  - `Behaviors/AutoScrollBehavior.cs`: `System.Windows.Controls.ListBox`, `System.Windows.Media.VisualTreeHelper`.
- **ViewModels & Runners (`MainWindowViewModel`, `ChatTurnViewModel`, `IApplicationRunner`, `ScopedApplicationRunner`, `IFileDialogService`)**:
  - Contain **zero** `System.Windows` or Win32 dependencies and can be moved directly into a `net10.0` class library.

---

## 2. Target UI Framework Selection

| Option | Target OS | XAML / MVVM Parity | Recommendation |
| :--- | :--- | :--- | :--- |
| **Avalonia UI (11.x)** | Windows, macOS, Linux | **Highest** — nearly 1:1 XAML, `CommunityToolkit.Mvvm`, `Inlines`, `TopLevel.StorageProvider`, `GridSplitter`, `FluentTheme` | **Recommended** for full desktop parity (Windows + macOS + Linux). |
| **.NET MAUI** | Windows, macOS (MacCatalyst), iOS, Android | Moderate — different XAML dialects, **no Linux support** | Choose only if mobile (iOS/Android) is required and Linux is not. |
| **ASP.NET Core / Blazor** | Any OS (Browser / Blazor Hybrid) | Low — requires rewriting XAML to Razor/HTML | Choose only if shifting from desktop app to web app. |

> **Recommendation:** Migrate the UI head to **Avalonia UI** while extracting ViewModels and scoped runners into a shared `Presentation.Core` (`net10.0`) library.

---

## 3. Target Solution Architecture

```text
PersonalRAGSystem/
├── src/
│   ├── PersonalRAGSystem.Domain/               # net10.0
│   ├── PersonalRAGSystem.Application/          # net10.0
│   ├── PersonalRAGSystem.Infrastructure/       # net10.0
│   ├── PersonalRAGSystem.Presentation.Core/    # net10.0 (NEW: ViewModels, IApplicationRunner, IFileDialogService)
│   └── PersonalRAGSystem.Presentation.Desktop/ # net10.0 (NEW: Avalonia UI Views, Behaviors, Styles, Program.cs)
└── tests/
    ├── PersonalRAGSystem.Domain.Tests/         # net10.0
    ├── PersonalRAGSystem.Application.Tests/    # net10.0
    ├── PersonalRAGSystem.Infrastructure.Tests/ # net10.0
    ├── PersonalRAGSystem.Architecture.Tests/   # net10.0
    └── PersonalRAGSystem.Presentation.Tests/   # net10.0
```

*(Optionally retain `Presentation.Wpf` in a separate Windows-only solution filter `.slnf` during the transition period.)*

---

## 4. Phased Migration Plan

### Phase 1: Extract `Presentation.Core` (`net10.0`)
1. Create `src/PersonalRAGSystem.Presentation.Core` (`net10.0`) referencing `Application`, `Domain`, `CommunityToolkit.Mvvm`, `Microsoft.Extensions.DependencyInjection.Abstractions`, and `Microsoft.Extensions.Logging.Abstractions`.
2. Move the following platform-agnostic files from `Presentation.Wpf` to `Presentation.Core`:
   - `ViewModels/MainWindowViewModel.cs`
   - `ViewModels/ChatTurnViewModel.cs`
   - `Services/IApplicationRunner.cs`
   - `Services/ScopedApplicationRunner.cs`
   - `Services/IFileDialogService.cs` (update `PickDocumentFiles()` to `Task<IReadOnlyList<string>> PickDocumentFilesAsync(CancellationToken cancellationToken)` because Avalonia's `IStorageProvider.OpenFilePickerAsync` is asynchronous!).
3. Update `MainWindowViewModel.UploadDocumentAsync` to `await _fileDialogService.PickDocumentFilesAsync(cancellationToken)`.
4. Update `Architecture.Tests` and `Presentation.Tests` to target `net10.0` (removing `net10.0-windows` coupling).

### Phase 2: Scaffold `Presentation.Desktop` (Avalonia UI on `net10.0`)
1. Create `src/PersonalRAGSystem.Presentation.Desktop` (`net10.0`) with `Avalonia`, `Avalonia.Desktop`, and `Avalonia.Themes.Fluent`.
2. Implement `Program.cs` and `App.axaml.cs` using `Microsoft.Extensions.Hosting` (`Host.CreateDefaultBuilder`) calling `AddApplication()`, `AddInfrastructure(context.Configuration)`, and `InitializeDatabaseAsync()`.
3. Implement `AvaloniaFileDialogService : IFileDialogService` using `TopLevel.GetTopLevel(mainWindow).StorageProvider.OpenFilePickerAsync(...)` with `AllowMultiple = true` and `FilePickerFileTypes` for `.pdf`, `.docx`, `.md`, `.markdown`, `.txt`, `.json`.
4. **Cross-Platform Storage Path Fix**:
   - Currently `appsettings.json` uses `"Data Source=knowledge_assistant.db"` relative to `AppContext.BaseDirectory`.
   - On macOS (`.app/Contents/MacOS/`) and Linux (`/usr/lib/...` or AppImage), the application directory is **read-only**.
   - Update `StorageOptions` / `App` initialization to resolve relative SQLite paths under `Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)/PersonalRAGSystem/knowledge_assistant.db` (creating the directory if missing).

### Phase 3: Port Views, Midnight Indigo Theme & Behaviors
1. **Theme & Palette (`Styles.axaml`)**:
   - Port the Midnight Indigo & Cyber-Violet palette (`#14142B` window, `#1D1C36` cards, `#252444` elevated/inputs, `#2E2D52` borders, `#6C72FF` / `#BE185D` / `#38BDF8` / `#34D399` / `#F87171` accents) to Avalonia `ResourceDictionary` and `ControlTheme`s.
   - Keep `DarkThemeContrastTests` updated to validate `Styles.axaml` (WCAG 2.1 AA `>= 4.5:1`).
2. **MainWindow (`MainWindow.axaml`)**:
   - Replace `ui:FluentWindow` + `ui:TitleBar` with Avalonia `Window` (`ExtendClientAreaToDecorationsHint="True"` for a unified `#14142B` title bar across Windows/macOS/Linux).
   - Port the header bar (`SYSTEM OK` pill, `ComboBox` role switcher), 3 KPI tiles, 3-column `Grid` + `GridSplitter`, `ListBox` templates, `KeyBinding` (`Return` -> `AskQuestionCommand`), and bottom status bar (`ProgressBar` / `IsIndeterminate`).
3. **Behaviors**:
   - **`MarkdownTextBehavior`**: Port `System.Windows.Controls.TextBlock` to `Avalonia.Controls.TextBlock` (`Avalonia.Controls.Documents.Run`, `LineBreak`, `FontWeight`, `FontStyle`). Note: Avalonia `SelectableTextBlock` also enables copying assistant answers!
   - **`AutoScrollBehavior`**: Port `VisualTreeHelper` to `Avalonia.VisualTree.VisualExtensions.FindDescendantOfType<ScrollViewer>(listBox)` and `scrollViewer.ScrollToEnd()`.
   - Update `MarkdownTextBehaviorTests` to run without `ApartmentState.STA` (using `Avalonia.Headless.XUnit` or direct inline verification).

### Phase 4: Cross-Platform Runtime & Packaging Verification
1. **SQLite Native Binaries**: Verify `Microsoft.EntityFrameworkCore.Sqlite` (`SQLitePCLRaw.bundle_e_sqlite3`) loads native `libe_sqlite3.so` (Linux) and `libe_sqlite3.dylib` (macOS arm64/x64).
2. **Ollama Connectivity**: Confirm `http://localhost:11434` works on macOS and Linux; document `OLLAMA_HOST` configuration if running Ollama in a container or remote host.
3. **Publish Targets**:
   - Windows: `dotnet publish -r win-x64 --self-contained true`
   - macOS (Apple Silicon): `dotnet publish -r osx-arm64 --self-contained true` (bundle as `.app`)
   - Linux: `dotnet publish -r linux-x64 --self-contained true`

### Phase 5: Update CI/CD (`.github/workflows/ci.yml`)
1. Expand `ci.yml` from `windows-latest` to a cross-platform matrix:
   - `os: [windows-latest, ubuntu-latest, macos-latest]`
2. Run `dotnet restore`, `dotnet build`, and `dotnet test` on all three OS runners.
3. Publish artifacts for `win-x64`, `linux-x64`, and `osx-arm64`.

---

## 5. Housekeeping & Risks

- **Package Cleanup**: Remove the unused `<PackageVersion Include="WPF.UI" Version="3.4.2.7" />` entry from `Directory.Packages.props` (and remove `WPF-UI` once `Presentation.Wpf` is retired).
- **Async File Picker Breaking Change**: Changing `IFileDialogService.PickDocumentFiles()` to `PickDocumentFilesAsync` affects `MainWindowViewModel` and `MainWindowViewModelTests` (minor, localized update).
- **Font Fallback**: `Consolas` in `MarkdownTextBehavior` is Windows-specific; use a cross-platform monospace font family stack (`"JetBrains Mono, Cascadia Mono, Menlo, Consolas, monospace"`).
- **macOS/Linux File Permissions**: Ensure `knowledge_assistant.db` is stored in `SpecialFolder.LocalApplicationData` rather than the read-only application bundle directory.
