# Phase 0 Architecture & Implementation Plan

> Status: **Phase 0 (docs only — no application code, SQL scripts, or containers created yet).**
> Project name: `incident-copilot` (provisional).
> Fictional domain: **BrightCart** (invented e-commerce store).

---

## 1. Problem, Product, and Scope

### Problem

Engineers investigating database and production incidents lose time searching for similar past cases and repeatedly running the same diagnostic SQL queries.

### Product

An ASP.NET Core API that accepts an incident description and returns:

- Similar past incidents (ranked by hybrid text + vector search).
- Read-only diagnostic queries executed against SQL Server, with guardrails and audit records.
- Ordered root-cause hypotheses, each backed by validated evidence citations (IDs from *this* analysis).
- When evidence is insufficient, an explicit `insufficient_evidence` response explaining what is missing.

### In Scope

- Fictional **BrightCart** SQL Server database with script-generated data and 5 planted problems.
- Catalog of 10 parameterized, read-only diagnostic queries.
- Hybrid retrieval (in-app BM25 + SQL Server native `VECTOR` exact search + RRF).
- Fixed two-call `Microsoft.Extensions.AI` pipeline with untrusted-data isolation, citation validation, and cost guard.
- Reproducible retrieval benchmark (Phase 2) and end-to-end evaluation harness (Phase 4).
- Minimal demo UI, README with diagram/results, and OpenTelemetry tracing (Phase 5).

### Out of Scope

- Automatically fixing or modifying the database.
- Jira or Slack integrations.
- Authentication / login.
- Multi-tenancy.
- Multi-agent orchestration.

---

## 2. Confirmed Versions (Checked 2026-12-25)

Exact NuGet patch versions will be pinned in Phase 1 via `Directory.Packages.props` and committed lock files (`RestorePackagesWithLockFile`).

| Component | Version / Image | Status | Official Link | Checked |
| --- | --- | --- | --- | --- |
| .NET SDK / Runtime | **.NET 10** (LTS, released 2025-11-11, EOS 2028-11-14) | GA (Active LTS) | https://dotnet.microsoft.com/platform/support/policy/dotnet-core | 2026-12-25 |
| ASP.NET Core | **10.0** (ships with .NET 10) | GA | https://learn.microsoft.com/dotnet/core/whats-new/dotnet-10/overview | 2026-12-25 |
| EF Core | **10.0** (`SqlVector<float>`, `EF.Functions.VectorDistance`) | GA | https://learn.microsoft.com/ef/core/what-is-new/ef-core-10.0/whatsnew | 2026-12-25 |
| SQL Server | **2025** (`mcr.microsoft.com/mssql/server:2025-latest`) — `VECTOR` & `VECTOR_DISTANCE` | GA | https://learn.microsoft.com/sql/t-sql/data-types/vector-data-type | 2026-12-25 |
| SQL Server DiskANN | `CREATE VECTOR INDEX` / `VECTOR_SEARCH` (on-premises) | Preview (`PREVIEW_FEATURES = ON`) — **not used** | https://learn.microsoft.com/sql/t-sql/statements/create-vector-index-transact-sql | 2026-12-25 |
| SQL Server FTS on Linux | `mssql-server-fts` (not in base Docker image) | Requires custom Dockerfile — **not used** | https://learn.microsoft.com/sql/linux/sql-server-linux-setup-full-text-search | 2026-12-25 |
| Microsoft.Extensions.AI | `IChatClient`, `IEmbeddingGenerator` | GA | https://learn.microsoft.com/dotnet/ai/microsoft-extensions-ai | 2026-12-25 |
| Microsoft Agent Framework | 1.0 (successor to Semantic Kernel & AutoGen) | GA — **not used** (see ADR-0002) | https://github.com/microsoft/agent-framework | 2026-12-25 |
| Local Embedding Model | `all-MiniLM-L6-v2` (ONNX, 384 dims, Apache-2.0) | Available (zero API cost) | https://huggingface.co/sentence-transformers/all-MiniLM-L6-v2 | 2026-12-25 |
| Testcontainers.MsSql | Latest stable compatible with .NET 10 (pinned in Phase 1) | GA | https://dotnet.testcontainers.org/modules/mssql/ | 2026-12-25 |
| xUnit | Latest stable (pinned in Phase 1) | GA | https://xunit.net/ | 2026-12-25 |
| OpenTelemetry .NET | Latest stable (Phase 5) | GA | https://opentelemetry.io/docs/languages/dotnet/ | 2026-12-25 |

> **Local tooling note (2026-12-25):** Only **.NET SDK 9.0.203** is currently installed on the development machine. Docker Server **28.3.3** is available. Installing the **.NET 10 SDK** is required before starting Phase 1.

---

## 3. Architecture

### Component Overview

```mermaid
flowchart LR
    Client["Client / Demo UI"] --> API["IncidentCopilot.Api (ASP.NET Core 10)"]
    API --> Pipeline["AnalysisPipeline"]

    Pipeline --> Search["IncidentSearch (BM25 + VECTOR + RRF)"]
    Pipeline --> Planner["DiagnosticPlanner (LLM call #1)"]
    Pipeline --> Runner["DiagnosticRunner (Guardrails + Audit)"]
    Pipeline --> Hyp["HypothesisGenerator (LLM call #2)"]
    Pipeline --> Validator["CitationValidator"]

    Search --> CopilotDb[("CopilotDb (copilot_app)")]
    Pipeline --> CopilotDb
    Runner --> Audit["DiagnosticRuns audit"]
    Audit --> CopilotDb
    Runner --> ShopDb[("ShopDb (diag_reader)")]

    Planner --> Budget["BudgetGuardChatClient"]
    Hyp --> Budget
    Budget --> LlmProvider["IChatClient Provider (Fake / Approved)"]
    Budget --> Usage["LlmUsage ledger"]
    Usage --> CopilotDb
```

### Request Sequence: `POST /api/analyses`

```mermaid
sequenceDiagram
    participant C as Client
    participant A as AnalysisPipeline
    participant S as IncidentSearch
    participant P as DiagnosticPlanner (LLM #1)
    participant R as DiagnosticRunner
    participant H as HypothesisGenerator (LLM #2)
    participant V as CitationValidator
    participant DB as CopilotDb
    participant SD as ShopDb (diag_reader)

    C->>A: POST /api/analyses (description, service?, occurredAt?)
    A->>S: 1. Hybrid search (top 5)
    S->>DB: Query VECTOR_DISTANCE + load text for BM25
    S-->>A: Similar incidents (INC-####)
    A->>P: 2. Plan up to 4 diagnostics (structured output)
    P-->>A: Candidate (id, typed params) list
    A->>A: 3. Validate IDs & params; drop & log invalid ones
    loop Each valid diagnostic
        A->>DB: 4a. Insert audit row (started)
        A->>R: 4b. Execute embedded .sql with guardrails
        R->>SD: Parameterized read-only query
        SD-->>R: Rows (capped) or timeout/error
        R-->>A: Result summary + rows
        A->>DB: 4c. Update audit row (completed/status)
    end
    A->>H: 5. Generate hypotheses (structured output, untrusted data fenced)
    H-->>A: Candidate hypotheses + citations (or unknown)
    A->>V: 6. Drop invalid citations & uncited hypotheses
    V-->>A: Validated hypotheses + rejectedCitations[]
    A->>A: 7. Unknown rule: if 0 hypotheses survive or model says unknown -> insufficient_evidence
    A->>DB: 8. Persist Analysis record
    A-->>C: JSON response
```

### Database Topology & Security Principals

One SQL Server 2025 container (`incident-copilot`, host port `14333`) hosts two separate databases:

| Database | Purpose | Contents |
| --- | --- | --- |
| `ShopDb` | Fictional **BrightCart** store | Orders, OrderItems, Customers, Inventory, AuditEvents, `ops.JobRuns`, `ops.TableSizeSnapshots`, planted problems |
| `CopilotDb` | Copilot application state | `Incidents` (with `VECTOR(384)` column), `Analyses`, `DiagnosticRuns` (audit), `LlmUsage` (cost ledger) |

Two least-privilege logins:

| Login | Grants | Explicit Denies |
| --- | --- | --- |
| `copilot_app` | Read/write on `CopilotDb` only | No access to `ShopDb` |
| `diag_reader` | `db_datareader` on `ShopDb`, `VIEW DATABASE PERFORMANCE STATE`, `VIEW SERVER PERFORMANCE STATE` | `DENY INSERT, UPDATE, DELETE, EXECUTE, ALTER` |

> **Security risk note:** Granting `VIEW SERVER PERFORMANCE STATE` allows `diag_reader` to inspect query text from other sessions in server-level DMVs. That is acceptable inside this isolated fictional sandbox, and is tracked in the Risks table (Section 13).

### Solution Layout

```text
src/
  IncidentCopilot.Api/             # ASP.NET Core minimal APIs, DI, OpenTelemetry (Phase 5)
  IncidentCopilot.Core/            # Contracts, pipeline, BM25, RRF, validators (pure C#, no infra)
  IncidentCopilot.Diagnostics/     # 10 diagnostic definitions, embedded .sql files, runner & guardrails (SqlClient)
  IncidentCopilot.Infrastructure/  # EF Core CopilotDb, embeddings, LLM clients, BudgetGuardChatClient
db/
  shop/                            # BrightCart schema, seed data, and planted-problem scripts
tools/
  IncidentCopilot.Eval/            # Phase 2 retrieval & Phase 4 end-to-end eval harness
tests/
  IncidentCopilot.Core.UnitTests/
  IncidentCopilot.Diagnostics.UnitTests/
  IncidentCopilot.IntegrationTests/  # Testcontainers (SQL Server 2025)
```

---

## 4. API Contracts

### Endpoints

| Phase | Method & Route | Purpose |
| --- | --- | --- |
| 1 | `GET /api/diagnostics` | List the diagnostic catalog and parameter schemas |
| 1 | `POST /api/diagnostics/{id}/runs` | Execute one diagnostic directly (no AI), with audit and guardrails |
| 2 | `GET /api/incidents/search?q=&mode=text\|vector\|hybrid&top=5` | Search past incidents by text, vector, or hybrid (RRF) |
| 3 | `POST /api/analyses` | Run full incident analysis pipeline |
| 3 | `GET /api/analyses/{id}` | Retrieve a persisted analysis |

### `POST /api/analyses` Request

```json
{
  "description": "Checkout latency spiked to 12s after 22:00 UTC and orders are timing out.",
  "service": "checkout-api",
  "occurredAt": "2026-12-24T22:15:00Z"
}
```

Validation rules:
- `description`: required string, length **20..4000** characters.
- `service`: optional string.
- `occurredAt`: optional `DateTimeOffset`.

### `POST /api/analyses` Response (Example)

```json
{
  "analysisId": "a7f3c9d2-4b10-4e8a-9c5e-1234567890ab",
  "status": "hypotheses",
  "similarIncidents": [
    {
      "id": "INC-0014",
      "title": "Checkout slowdown during evening traffic peak",
      "score": 0.0318,
      "matchedBy": ["text", "vector"]
    }
  ],
  "diagnostics": [
    {
      "id": "DIAG-MISSING-INDEX",
      "runId": "01941234-abcd-7ef0-8000-000000000001",
      "parameters": { "top": 10 },
      "status": "ok",
      "durationMs": 42,
      "rowCount": 3,
      "truncated": false,
      "summary": "High-impact missing index suggestion on dbo.Orders (CustomerId).",
      "rows": []
    }
  ],
  "hypotheses": [
    {
      "rank": 1,
      "cause": "Full scan on dbo.Orders by CustomerId due to a missing index.",
      "confidence": "high",
      "evidence": [
        { "source": "DIAG-MISSING-INDEX", "detail": "Top suggestion on dbo.Orders (CustomerId) with high impact score." },
        { "source": "INC-0014", "detail": "Similar checkout latency incident resolved by adding index on CustomerId." }
      ]
    }
  ],
  "unknown": null,
  "rejectedCitations": [],
  "usage": {
    "inputTokens": 1840,
    "outputTokens": 310,
    "estimatedCostUsd": 0.0,
    "latencyMs": 1420
  }
}
```

Field contracts:
- `status`: `"hypotheses"` | `"insufficient_evidence"`.
- `diagnostics[].status`: `"ok"` | `"timeout"` | `"error"` | `"row_limit"`.
- `hypotheses[].confidence`: `"high"` | `"medium"` | `"low"`.
- `unknown`: `null` when `status == "hypotheses"`, otherwise `{ "reason": string, "missing": string[] }`.
- `rejectedCitations`: IDs returned by the LLM that failed validation and were stripped.

### Core Internal Interfaces (`IncidentCopilot.Core`)

- `IDiagnostic`: `Id`, `Description`, `Parameters` schema, `Validate(parameters)`, `SqlResource`.
- `IDiagnosticRunner`: executes a validated diagnostic with guardrails and returns a typed result.
- `IIncidentSearch`: searches incidents by `text`, `vector`, or `hybrid`.
- `IDiagnosticPlanner`: chooses up to 4 catalog diagnostics for an incident.
- `IHypothesisGenerator`: produces ranked hypotheses with citations or an explicit unknown result.
- `ICitationValidator`: verifies every citation against allowed IDs from the current analysis.
- All LLM and embedding calls go strictly through `IChatClient` and `IEmbeddingGenerator<string, Embedding<float>>`.

---

## 5. Planted Problems in `ShopDb` (BrightCart)

Five reproducible, fictional problems plus distractor data and no-cause scenarios:

| ID | Problem | How It Is Planted |
| --- | --- | --- |
| **P1** | Missing index | ~500,000 rows in `dbo.Orders` queried by `CustomerId` without a supporting index, plus a workload script that populates Query Store and missing-index DMVs. |
| **P2** | Blocking | Dynamic scenario harness holds an open transaction modifying `dbo.Inventory` while a second session waits on the lock. Runs only in tests and live demos. |
| **P3** | Table growth | `dbo.AuditEvents` bloated by simulated "debug logging left on", backed by historical growth rows in `ops.TableSizeSnapshots`. |
| **P4** | Job failure | `ops.JobRuns` records nightly failures for `InventorySync`. One error message intentionally contains a **prompt-injection string** to test untrusted-data handling. |
| **P5** | Inconsistent data | `dbo.Orders.Total` differs from the sum of `dbo.OrderItems` (simulated rounding-bug release), plus a small set of negative `dbo.Inventory` quantities. |

Distractor records (benign slow queries, old resolved job warnings, healthy tables) and no-cause test incidents prevent trivial keyword shortcuts and test the `insufficient_evidence` path.

---

## 6. Diagnostic Catalog (10 Queries)

All SQL lives in embedded `.sql` files inside `IncidentCopilot.Diagnostics`.

| ID | What It Checks | Parameters & Validation | Primarily Detects |
| --- | --- | --- | --- |
| `DIAG-BLOCKING` | Active blocking sessions and wait chains | `minWaitSeconds` (int, 1..600) | P2 |
| `DIAG-SLOW-QUERIES` | Top slow queries from Query Store | `lookbackHours` (int, 1..168), `top` (int, 1..20) | P1, general latency |
| `DIAG-MISSING-INDEX` | Missing index DMV recommendations | `top` (int, 1..20) | P1 |
| `DIAG-TABLE-GROWTH` | Table size trend from `ops.TableSizeSnapshots` | `tableName` (must exist in `sys.tables`), `lookbackDays` (int, 1..90) | P3 |
| `DIAG-JOB-FAILURES` | Failed job entries from `ops.JobRuns` | `jobName` (optional string), `lookbackHours` (int, 1..168) | P4 |
| `DIAG-ORDER-TOTAL-MISMATCH` | Orders where `Total != SUM(item totals)` | `since` (date/datetimeoffset) | P5 |
| `DIAG-NEGATIVE-STOCK` | SKUs with quantity `< 0` in `dbo.Inventory` | none | P5 |
| `DIAG-WAIT-STATS` | Top SQL Server wait stats | `top` (int, 1..20) | Broad triage |
| `DIAG-LONG-TRANSACTIONS` | Open transactions exceeding duration threshold | `minOpenSeconds` (int, 1..3600) | P2 |
| `DIAG-STALE-STATS` | Tables with high modification ratio since last stats update | `minModificationPct` (int, 1..100) | Query plan regressions |

### Execution Guardrails

- Command timeout: **5 s** default, **15 s** hard max.
- Connection preamble: `SET LOCK_TIMEOUT 2000; SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;`.
- Row limit: `TOP (@maxRows)` in SQL **and** reader hard-stop at **200 rows** (sets `truncated = true`).
- Cell size limit: string values truncated at **1 KB**.
- Parameters bound exclusively via `SqlParameter`.
- Audit row inserted into `CopilotDb.dbo.DiagnosticRuns` *before* execution and updated *after*.
- Tests prove `diag_reader` cannot `INSERT`/`UPDATE`/`DELETE`/`CREATE`/`EXECUTE`, and static unit tests confirm no catalog `.sql` contains DML/DDL keywords.

---

## 7. Retrieval Design (Phase 2)

- **Text search:** in-app **BM25** over incident title, symptoms, and tags (pure C# in `IncidentCopilot.Core`).
- **Vector search:** exact `VECTOR_DISTANCE('cosine', Embedding, @queryVector)` over SQL Server 2025 native `VECTOR(384)`.
- **Hybrid fusion:** **Reciprocal Rank Fusion (RRF)** with `k = 60`.
- **Embeddings:** local ONNX `all-MiniLM-L6-v2` (Apache-2.0, zero cost) behind `IEmbeddingGenerator<string, Embedding<float>>`. Unit tests use a deterministic fake embedder.
- **Benchmark:** ~30 paraphrased queries written separately from the 60 fictional incidents. Compare **text-only vs vector-only vs hybrid** using **Recall@5** and **MRR**, reporting raw counts alongside ratios.

See [ADR-0001](adr/0001-hybrid-retrieval-sqlserver-vector-bm25-rrf.md).

---

## 8. AI Pipeline & Untrusted-Data Contract (Phase 3)

- Fixed **two-call** pipeline using `GetResponseAsync<T>` structured outputs (`Temperature = 0`, fixed `MaxOutputTokens`).
- **No tool calling:** code validates and executes diagnostics between Call 1 and Call 2.
- **Untrusted-data fencing:** incident descriptions, retrieved incident records, and diagnostic query results are JSON-encoded inside explicit `<untrusted_data>` blocks in user messages and are **never** inserted into the system prompt.
- **Enforcement in code:** catalog whitelist, parameter validation, execution limits, and post-generation citation checks guarantee that even a successful prompt injection can at worst affect hypothesis wording while citing real evidence—it can never trigger arbitrary actions or fabricate citations.
- **Automated prompt-injection tests** (using a scripted `FakeChatClient`) inject adversarial strings via:
  1. The caller's incident description.
  2. A seeded historical incident row.
  3. A `ShopDb` `ops.JobRuns` error message.
  Each test asserts: no uncatalogued diagnostic runs; fake citations are rejected; injected text appears only inside `<untrusted_data>` in the captured prompt; the system prompt is completely unchanged.

See [ADR-0002](adr/0002-ai-orchestration-meai-fixed-pipeline.md) and [ADR-0003](adr/0003-diagnostic-execution-and-untrusted-data-boundary.md).

---

## 9. Evaluation Plan (Phase 4)

- **Dataset:** 40 fictional evaluation cases split **25 dev / 15 final test**.
- The split is fixed by random seed and committed **together with the SHA-256 hash of the test file** before any prompt tuning begins.
- **Metrics:**
  - Right root cause at rank **1**.
  - Right root cause in top **3**.
  - Valid-citation rate.
  - Correct `insufficient_evidence` (precision and recall).
  - Cost (USD) and latency (**p50 / p95**).
- **Baseline:** the exact same model given only the incident description and similar incidents (**no diagnostics**).
- **Reporting:** always publish **raw counts** (e.g. `11/15`) alongside percentages because `n` is small, and publish a full failure breakdown under `docs/eval/`.

---

## 10. Cost & Safety Guardrails

- `BudgetGuardChatClient : DelegatingChatClient` wraps the real `IChatClient`.
- Before each call: estimates worst-case cost from input token count and `MaxOutputTokens`, checks against the persisted `LlmUsage` ledger and configured cap, and **refuses the call** if it would exceed the cap.
- After each call: persists actual input/output tokens, model name, timestamp, and computed cost.
- Before any paid API call (Phase 3 real test / Phase 4), propose the exact model, official pricing link, and cap to João and wait for explicit OK.
- Keys come exclusively from `dotnet user-secrets` or environment variables—never from chat or git.

---

## 11. Observability (Phase 5)

- **OpenTelemetry** instrumentation for:
  - ASP.NET Core HTTP requests.
  - `Microsoft.Data.SqlClient` commands.
  - `Microsoft.Extensions.AI` via `UseOpenTelemetry` (GenAI semantic conventions).
- Local visualization using the standalone **Aspire Dashboard** container.
- Azure deployment is deferred and requires João's explicit OK plus a written cost estimate.

---

## 12. Roadmap

| Phase | Deliverables | Exit Criteria |
| --- | --- | --- |
| **0** (current) | `AGENTS.md`, `CLAUDE.md`, `docs/PLAN.md`, 3 ADRs, Phase 0 interview pack | Docs committed locally; João's OK before Phase 1 |
| **1** | .NET 10 solution, CPM + lock files, `ShopDb` + 5 planted problems, 10 diagnostics (no AI), `diag_reader` + guardrails + audit, Testcontainers tests, GitHub Actions CI, `Citations.FindInvalid` exercise | Clean-clone `restore --locked-mode`, `build -warnaserror`, `test`, `git status`, `git log` |
| **2** | 60 fictional incidents, local ONNX embedder, `CopilotDb` `VECTOR(384)`, BM25 + RRF, search endpoint, ~30-query benchmark (text vs vector vs hybrid) | Benchmark table committed + clean-clone verification |
| **3** | Two-call `Microsoft.Extensions.AI` pipeline, `BudgetGuardChatClient`, untrusted-data fencing, `CitationValidator`, `insufficient_evidence`, `FakeChatClient` + injection tests | All unit/integration tests pass with zero paid calls + approval gate for real model |
| **4** | 40-case eval (25 dev / 15 locked test with SHA-256), baseline without diagnostics, failure analysis published in `docs/eval/` | Metrics table with raw counts + failure write-up |
| **5** | Minimal demo UI, README with Mermaid diagram & results, OpenTelemetry + local Aspire Dashboard | Clean-clone verification + optional Azure cost estimate (only if requested) |

---

## 13. Risks & Mitigations

| Risk | Impact | Mitigation |
| --- | --- | --- |
| .NET 10 SDK not installed locally (only 9.0.203 present) | Blocks Phase 1 build | Ask João for OK to install .NET 10 SDK before Phase 1 |
| SQL Server 2025 container requires >= 2 GB RAM and starts slowly in CI | Slow or flaky CI | Dedicated CI timeout, container reuse where supported, clear setup docs |
| DMV / Query Store data is non-deterministic (flush intervals, timing) | Flaky integration tests | Scenario harness with explicit workload + Query Store flush + bounded polling |
| DiskANN vector index is preview on-premises | Instability / preview flag | Do not use DiskANN; use GA exact `VECTOR_DISTANCE` (ADR-0001) |
| Full-Text Search missing from official Linux image | Custom Docker image & fragile CI | Use in-app BM25 in `IncidentCopilot.Core` (ADR-0001) |
| Prompt injection via description, history, or DB rows | Manipulated output or unsafe calls | Defense in depth + scripted injection tests (ADR-0003) |
| Eval leakage or overfitting (only 25 dev cases) | Inflated accuracy claims | Fixed seed split + SHA-256 of test file before tuning; report raw counts |
| LLM non-determinism | Noisy eval comparisons | `Temperature = 0`, structured output, fixed prompts, record model snapshot |
| API cost overrun | Unexpected spend | `BudgetGuardChatClient` + persisted ledger + explicit OK before paid calls |
| `VIEW SERVER PERFORMANCE STATE` exposes other sessions' query text | Data exposure in shared prod DB | Acceptable in isolated fictional `BrightCart` sandbox; documented in ADR-0003 |
| Fictional problems are too easy | Misleadingly high accuracy | Add distractors, overlapping symptoms, and no-cause cases |
| Large local ONNX model file (~90 MB) | Bloated git repo | Download via script; `.gitignore` ignores `*.onnx` |
| Windows dev vs Linux CI line endings | Diff noise / broken shell scripts | `.gitattributes` enforces LF default, CRLF only for `.sln`/`.ps1` |

---

## 14. Similar Tools

| Tool | Link | What It Does | How `incident-copilot` Differs |
| --- | --- | --- | --- |
| **HolmesGPT** | https://github.com/HolmesGPT/holmesgpt | CNCF Sandbox agentic RCA where an LLM runs a tool loop across Kubernetes and observability data. | Fixed 10-query catalog, SQL Server focused, no free agent loop, strict citation validator, and published eval harness. |
| **Azure SRE Agent** | https://learn.microsoft.com/azure/sre-agent/overview | Managed Azure service with broad telemetry that can orchestrate governed mitigations. | Local/self-hosted, strictly read-only, never remediates, and scoped to SQL Server incidents. |
| **SQL Server First Responder Kit** | https://github.com/BrentOzarULTD/SQL-Server-First-Responder-Kit | Battle-tested expert diagnostic scripts for SQL Server DBAs (no retrieval or ranked hypotheses). | Combines hybrid incident retrieval with evidence-cited hypotheses; all our queries are written from scratch (nothing copied). |
| **Datadog Bits AI SRE** | https://docs.datadoghq.com/bits_ai/ | Commercial SaaS assistant tightly coupled to Datadog telemetry. | Self-contained SQL Server sandbox, zero SaaS lock-in, open evaluation methodology. |
| **incident.io AI** | https://incident.io/ai | Commercial Slack-centric incident management platform with AI summaries and similar-incident features. | API-first SQL Server diagnostics with validated database evidence citations and explicit `insufficient_evidence`. |
| **Redgate Monitor** | https://www.red-gate.com/products/redgate-monitor/ | Continuous SQL Server monitoring and alerting platform (rather than per-incident evidence-cited hypothesis generation). | Triggered per incident description; pairs historical case retrieval with bounded diagnostic execution and cited hypotheses. |
