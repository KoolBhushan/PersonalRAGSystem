# Personal RAG System — Performance Benchmark Report

> **Captured:** 2026-12-23 19:10:37 UTC  
> **Environment:** Microsoft Windows 10.0.26300 | X64 | .NET 10.0.16

---

## 1. Benchmark Dataset

| Metric | Value |
| :--- | :--- |
| **Source Repository** | https://huggingface.co/datasets/ajverse/ML-PDFs-RAG/resolve/main/dsi(101).pdf |
| **PDF File** | `dsi(101).pdf` |
| **File Size** | 1.78 MB |
| **Extracted Pages** | 73 pages |
| **Extracted Characters** | 1,44,318 chars |
| **AI Chat Provider** | `Ollama` (`qwen3.5:4b`) |
| **Embedding Provider** | `Ollama` (`nomic-embed-text`, 768-dim) |

## 2. Ingestion & Indexing Performance

| Pipeline Stage | Duration (ms) | Throughput / Output |
| :--- | ---: | :--- |
| **PDF Text Extraction (`PdfPig`)** | 961 | 73 pages (76.0 pages/sec) |
| **Sliding-Window Chunking** | 4 | 211 chunks (avg 781 chars/chunk) |
| **Embedding Generation** | 8,147 | 25.9 chunks/sec |
| **End-to-End Ingestion (incl. SQLite + VectorStore)** | 3,458 | 1.32 MB SQLite DB |
| **Peak Process Memory (Working Set)** | — | 132.2 MB |

## 3. Query, Retrieval & Grounding Benchmark

| Scenario | Total Latency (ms) | LLM Latency (ms) | Citations | Top Score | Tokens | Grounded | Answer Preview |
| :--- | ---: | ---: | ---: | ---: | ---: | :---: | :--- |
| In-Document (p.2) | 12,985 | 12,719 | 5 | 0.70 | 1,299 | Yes | Unauthorized use or dissemination of the materials is strictly prohibited.  Note: Retrieved sources contain differing... |
| In-Document (p.26) | 14,268 | 13,421 | 5 | 0.77 | 1,504 | Yes | Based on the provided documents, Chapter 2 "Applying Machine Learning" describes machine learning as a systematic app... |
| In-Document (p.50) | 9,622 | 9,566 | 5 | 0.67 | 1,431 | Yes | CHAPTER 4 "Getting Started with Machine Learning" focuses on the best approach to begin enabling machine learning to ... |
| Negative Control (Out-of-Scope) | 79 | 0 | 0 | 0.00 | 0 | No (Refused) | I do not know. No relevant information was found in the documents you are authorized to access. |
| Unauthorized Role Check | 5 | 0 | 0 | 0.00 | 0 | No (Refused) | I do not know. No relevant information was found in the documents you are authorized to access. |

## 4. How to Reproduce

```powershell
./benchmarks/Run-RagBenchmark.ps1
```
