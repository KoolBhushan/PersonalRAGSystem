param(
    [string]$PdfUrl = "https://huggingface.co/datasets/ajverse/ML-PDFs-RAG/resolve/main/dsi(101).pdf",
    [string]$PdfFileName = "dsi(101).pdf",
    [string]$Provider = "Ollama",
    [string]$Endpoint = "http://localhost:11434",
    [string]$Model = "qwen3.5:4b",
    [string]$EmbeddingProvider = "LocalDeterministic",
    [string]$EmbeddingModel = "nomic-embed-text",
    [double]$MinimumScore = 0.28,
    [string]$OutputMarkdown = "BENCHMARK.md"
)

$ErrorActionPreference = "Stop"
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Split-Path -Parent $scriptDir
$dataDir = Join-Path $scriptDir "data"
$pdfPath = Join-Path $dataDir $PdfFileName
$outPath = Join-Path $repoRoot $OutputMarkdown

New-Item -ItemType Directory -Force -Path $dataDir | Out-Null

if (-not (Test-Path $pdfPath)) {
    Write-Host "Downloading benchmark PDF from Hugging Face..."
    Invoke-WebRequest -Uri $PdfUrl -OutFile $pdfPath -TimeoutSec 60
}

Write-Host "Running PersonalRAGSystem Benchmark on $PdfFileName..."
dotnet run --project (Join-Path $scriptDir "PersonalRAGSystem.Benchmark") --configuration Release -- `
    --pdf $pdfPath `
    --provider $Provider `
    --endpoint $Endpoint `
    --model $Model `
    --embedding-provider $EmbeddingProvider `
    --embedding-model $EmbeddingModel `
    --min-score $MinimumScore `
    --source-url $PdfUrl `
    --out $outPath
