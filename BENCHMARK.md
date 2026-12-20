# Personal RAG System — Performance Benchmark Report

> **Captured:** 2026-12-20 13:45:44 UTC  
> **Environment:** Microsoft Windows 10.0.26300 | X64 | .NET 10.0.16

---

## 1. Benchmark Dataset

| Metric | Value |
| :--- | :--- |
| **Source Repository** | https://huggingface.co/datasets/ajverse/ML-PDFs-RAG/resolve/main/dsi(101).pdf |
| **PDF File** | `dsi(101).pdf` |
| **File Size** | 1.78 MB |
| **Extracted Pages** | 73 pages |
| **Extracted Characters** | 1,44,758 chars |
| **AI Chat Provider** | `Ollama` (`qwen3.5:4b`) |
| **Embedding Provider** | `Ollama` (`nomic-embed-text`, 768-dim) |

## 2. Ingestion & Indexing Performance

| Pipeline Stage | Duration (ms) | Throughput / Output |
| :--- | ---: | :--- |
| **PDF Text Extraction (`PdfPig`)** | 988 | 73 pages (73.9 pages/sec) |
| **Sliding-Window Chunking** | 2 | 212 chunks (avg 780 chars/chunk) |
| **Embedding Generation** | 51,861 | 4.1 chunks/sec |
| **End-to-End Ingestion (incl. SQLite + VectorStore)** | 3,508 | 1.27 MB SQLite DB |
| **Peak Process Memory (Working Set)** | — | 141.2 MB |

## 3. Query, Retrieval & Grounding Benchmark

| Scenario | Total Latency (ms) | LLM Latency (ms) | Citations | Top Score | Tokens | Grounded | Answer Preview |
| :--- | ---: | ---: | ---: | ---: | ---: | :---: | :--- |
| In-Document (p.2) | 11,300 | 2,565 | 5 | 0.70 | 1,268 | Yes | Based on the provided documents, unauthorized use of these materials is strictly prohibited. Any dissemination or dis... |
| In-Document (p.26) | 7,367 | 7,334 | 5 | 0.66 | 1,439 | Yes | Based on the provided documents, here is an explanation of **CHAPTER 2: Applying Machine Learning**:  *   **Core Obje... |
| In-Document (p.50) | 7,983 | 7,954 | 5 | 0.63 | 1,475 | Yes | Based on the provided documents, Chapter 4 "Getting Started with Machine Learning" outlines a systematic approach to ... |
| Negative Control (Out-of-Scope) | 2,419 | 893 | 5 | 0.22 | 1,086 | Yes | I do not know based on the provided documents. |
| Unauthorized Role Check | 1 | 0 | 0 | 0.00 | 0 | No (Refused) | I do not know. No relevant information was found in the documents you are authorized to access. |

## 4. How to Reproduce

```powershell
./benchmarks/Run-RagBenchmark.ps1
```
