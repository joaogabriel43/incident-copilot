# ADR-0001: Hybrid Retrieval Using SQL Server Native VECTOR, In-App BM25, and RRF

- **Status:** Proposed
- **Date:** 2026-12-25

## Context

`incident-copilot` needs to retrieve the top-5 similar incidents from a fictional corpus of 60 incidents using both lexical (text) and semantic (vector) signals. Project decisions require keeping storage in SQL Server in Docker and preferring native SQL Server vector support if stable.

As of 2026-12-25, SQL Server 2025 provides:

- **GA:** native `VECTOR(n)` data type and exact `VECTOR_DISTANCE()` function, with EF Core 10 mapping via `SqlVector<float>` and `EF.Functions.VectorDistance()`.
- **Preview (on-premises):** `CREATE VECTOR INDEX` (DiskANN) and `VECTOR_SEARCH()`, requiring `ALTER DATABASE SCOPED CONFIGURATION SET PREVIEW_FEATURES = ON`.
- **Linux container limitation:** the official `mcr.microsoft.com/mssql/server:2025-latest` image does not ship Full-Text Search (`mssql-server-fts`); enabling it requires a custom Dockerfile installing the package via `apt`.

## Decision

1. **Vector search:** Store 384-dimensional embeddings in `CopilotDb` using SQL Server 2025's GA native `VECTOR(384)` column type and query exact cosine distance with `EF.Functions.VectorDistance("cosine", ...)`.
2. **Text search:** Run an in-app **BM25** scorer in `IncidentCopilot.Core` over incident title, symptoms, and tags (pure C#, deterministic, fully unit-testable).
3. **Fusion:** Combine the lexical and vector rankings using **Reciprocal Rank Fusion (RRF)** with `k = 60`.
4. **Embedding generation:** Generate embeddings behind `IEmbeddingGenerator<string, Embedding<float>>` using a local ONNX `all-MiniLM-L6-v2` model (Apache-2.0, zero runtime API cost). Unit tests use a deterministic fake embedder.

## Alternatives Considered

| Alternative | Why Rejected |
| --- | --- |
| **SQL Server DiskANN vector index (`CREATE VECTOR INDEX` + `VECTOR_SEARCH`)** | Still a preview feature on-premises in SQL Server 2025 requiring `PREVIEW_FEATURES = ON`. Unnecessary complexity and zero practical benefit at 60 rows, where exact scan is instantaneous. |
| **SQL Server Full-Text Search (`CONTAINSTABLE`)** | Not pre-installed in the official SQL Server 2025 Linux image; requires maintaining a custom Dockerfile and running `apt` during builds/CI (slower and more brittle). Ranking scores are also opaque and harder to inspect/test than in-app BM25. |
| **External vector database (Qdrant, pgvector, etc.)** | Adds extra infrastructure to operate and contradicts the closed decision to use SQL Server. |
| **`VARBINARY(MAX)` vectors with C# cosine similarity** | Kept only as an explicit fallback if EF Core 10's `SqlVector<float>` / SQL Server 2025 `VECTOR` integration hits an unexpected blocker in Phase 2. |

## Consequences

- **Positive:** Uses only GA SQL Server 2025 features and the official container image unmodified; text, vector, and RRF logic are transparent and easy to benchmark and unit-test independently.
- **Positive:** Zero paid API calls required for embeddings during development, testing, or Phase 2 evaluation.
- **Negative:** In-app BM25 loads text fields into memory, which will not scale indefinitely.
- **Negative:** Local ONNX model weights (~90 MB) must be fetched by a setup script and kept out of git (`.gitignore`).

## Revisit When

- The incident corpus grows beyond roughly **10,000 rows** (revisit SQL Server FTS / external search index for lexical search, and revisit DiskANN once it reaches GA on-premises for SQL Server).
- EF Core 10 `SqlVector<float>` translation fails on a required query pattern (fall back to `VARBINARY(MAX)` + C# cosine, or parameterized raw SQL using `VECTOR_DISTANCE`).
