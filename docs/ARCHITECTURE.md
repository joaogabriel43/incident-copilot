# Architecture & Contracts

> Status: Sprint 0 baseline (updated as sprints progress).
> Fictional domain: **BrightCart** (e-commerce store).

## 1. Component Diagram

```mermaid
flowchart LR
    User["Investigator / Browser"] --> UI["Razor Pages UI (IncidentCopilot.Api)"]
    User --> API["Minimal APIs (127.0.0.1:5080)"]
    UI --> Pipeline["AnalysisPipeline (Core)"]
    API --> Pipeline

    Pipeline --> Search["IncidentSearch (Core + Infrastructure)"]
    Pipeline --> Planner["DiagnosticPlanner (IChatClient #1)"]
    Pipeline --> Runner["DiagnosticRunner (Infrastructure)"]
    Pipeline --> Hyp["HypothesisGenerator (IChatClient #2)"]
    Pipeline --> Validator["CitationValidator (Core)"]

    Search --> CopilotDb[("CopilotDb (copilot_app)")]
    Pipeline --> CopilotDb
    Runner --> Audit["DiagnosticRuns Audit"]
    Audit --> CopilotDb
    Runner --> ShopDb[("ShopDb (diag_reader)")]

    Planner --> Budget["BudgetGuardChatClient"]
    Hyp --> Budget
    Budget --> Provider["Fake | Ollama (local) | OpenAI (off)"]
    Budget --> CopilotDb

    Evals["IncidentCopilot.Evals CLI"] --> ShopDbAdmin["ShopDb Scenarios (admin)"]
    ShopDbAdmin --> ShopDb
    Evals --> CopilotDb
    Evals --> Pipeline
```

## 2. Sequence Diagram (`POST /api/analyses`)

```mermaid
sequenceDiagram
    participant C as Client
    participant P as AnalysisPipeline
    participant S as IncidentSearch
    participant L1 as IChatClient (Planner)
    participant R as DiagnosticRunner
    participant L2 as IChatClient (Hypotheses)
    participant V as CitationValidator
    participant CDB as CopilotDb
    participant SDB as ShopDb (diag_reader)

    C->>P: POST /api/analyses
    P->>P: 1. Validate description (20..4000 chars)
    P->>S: 2. Search top 5 similar incidents
    S->>CDB: Query incidents (+ vectors)
    S-->>P: INC-#### results
    opt Embedding service fails (API only, TextSearchFallback = true)
        P->>S: 2b. Search again in text mode + add warning
    end
    P->>L1: 3. Choose <= 4 diagnostics (structured JSON)
    alt Planner succeeds
        L1-->>P: Candidate (id, params) list
        P->>P: 4. Validate catalog IDs & param ranges
    else Planner fails / times out
        P->>P: Fallback: union of relatedDiagnostics (<= 4)
    end
    loop Each valid diagnostic
        P->>CDB: 5a. Insert audit row (started)
        P->>R: 5b. Execute fixed SQL with guardrails
        R->>SDB: Parameterized read-only query
        SDB-->>R: Rows (capped) or timeout/error
        R-->>P: Result + C# Finding
        P->>CDB: 5c. Update audit row (final status)
    end
    P->>L2: 6. Generate <= 3 hypotheses or unknown (<untrusted_data>)
    alt Hypotheses succeeds
        L2-->>P: Candidate hypotheses + citations
        P->>V: 7. Strip invalid citations & drop uncited hypotheses
        V-->>P: Validated hypotheses + rejectedCitations
        P->>P: 8. If 0 survive or unknown -> insufficient_evidence
    else Hypotheses fails / times out
        P->>P: Status = ai_unavailable (return incidents + diagnostics + warning)
    end
    P->>CDB: 9. Persist Analysis record
    P-->>C: AnalysisResponse JSON
```

## 3. Solution Layout

```text
src/
  IncidentCopilot.Core/            # Pure logic: contracts, enums, 8 diagnostic defs + embedded .sql + interpreters, BM25, RRF, CitationValidator, prompts, pipeline, metrics
  IncidentCopilot.Infrastructure/  # SqlClient runner, ShopDb installer/seeder/8 scenarios, EF Core CopilotDb, Ollama/OpenAI wiring, BudgetGuardChatClient
  IncidentCopilot.Api/             # ASP.NET Core minimal APIs, Razor Pages UI, ProblemDetails, rate limiting, loopback guard, OpenTelemetry
  IncidentCopilot.Evals/           # CLI: setup, seed, scenario, embed, retrieval-bench, eval dev|final
tests/
  IncidentCopilot.UnitTests/       # Pure unit tests (xUnit v3)
  IncidentCopilot.IntegrationTests/# Testcontainers SQL Server 2025 + WebApplicationFactory tests
```

## 4. HTTP Contracts

| Endpoint | Sprint | Purpose |
| --- | --- | --- |
| `GET /health` | 6 | Health check |
| `GET /api/diagnostics` | 2 / 6 | List the 8 diagnostics and parameter schemas |
| `POST /api/analyses` | 6 | Create and run an incident analysis (rate-limited) |
| `GET /api/analyses/{id}` | 6 | Retrieve a persisted analysis |

### Request (`POST /api/analyses`)

```json
{
  "description": "Checkout orders are timing out and database sessions appear blocked.",
  "service": "checkout-api",
  "occurredAt": "2026-11-30T11:45:00Z"
}
```

- `description`: required, 20..4000 characters.
- `service`, `occurredAt`: optional.

### Response Schema

- `analysisId`: GUID string.
- `status`: `"hypotheses"` | `"insufficient_evidence"` | `"ai_unavailable"`.
- `warning`: nullable string (populated on `ai_unavailable`, planner fallback, or text-search fallback). Never contains exception text; technical details go to the server log. Database failures are not converted to `ai_unavailable` by the search fallback.
- `similarIncidents[]`: `{ id, title, causeCode, score, matchedBy[] }`.
- `diagnostics[]`: `{ id, runId, parameters, status, durationMs, rowCount, truncated, finding: { severity, summary, facts[] }, rows[] }`.
  - `status`: `"ok"` | `"timeout"` | `"error"` | `"row_limit"`.
- `hypotheses[]` (max **3**):
  ```json
  {
    "rank": 1,
    "causeCode": "blocking",
    "cause": "Open transaction on dbo.Inventory is blocking checkout updates.",
    "confidence": "high",
    "citations": ["DIAG-BLOCKING", "INC-0012"],
    "evidence": "DIAG-BLOCKING reported session waiting > 5s on Inventory."
  }
  ```
- `unknown`: nullable `{ reason, missing[] }` (present when `status == "insufficient_evidence"`).
- `rejectedCitations[]`: invalid citation IDs stripped by `CitationValidator`.
- `droppedDiagnostics[]`: invalid/unknown diagnostic choices rejected before execution.
- `usage`: `{ model, inputTokens, outputTokens, estimatedCostUsd, latencyMs }`.

### Closed Cause Codes (`CauseCode`)

`blocking`, `slow_query`, `missing_index`, `table_growth`, `job_failure`, `stock_payment_mismatch`, `duplicate_records`, `volume_shift`, `external_dependency`, `deployment_config`, `other`.

*(Unknown/insufficient evidence is represented by `status = "insufficient_evidence"`, not a cause code.)*

## 5. Diagnostic Catalog (8 Diagnostics)

| ID | Description | Parameters | Required Permission (`diag_reader`) |
| --- | --- | --- | --- |
| `DIAG-BLOCKING` | Active blocked sessions and their blocking session/query | `minWaitSeconds` (1..600) | `VIEW SERVER PERFORMANCE STATE` |
| `DIAG-SLOW-QUERIES` | Slowest queries in Query Store during lookback window | `lookbackMinutes` (1..10080), `top` (1..20) | `VIEW DATABASE PERFORMANCE STATE` |
| `DIAG-MISSING-INDEX` | Queries/tables with high-impact missing index suggestions | `top` (1..20) | `VIEW SERVER PERFORMANCE STATE`, `VIEW DEFINITION ON SCHEMA::dbo` (metadata-only so `OBJECT_SCHEMA_NAME`/`OBJECT_NAME` resolve without `SELECT`) |
| `DIAG-TABLE-GROWTH` | Abnormal table size growth from `ops.TableSizeSnapshots` *(simulated snapshot history, not live `sys.dm_db_partition_stats`)* | `lookbackDays` (1..90), `minGrowthPct` (1..1000) | `SELECT` on `ops.TableSizeSnapshots`, `ops.SimulationClock` |
| `DIAG-JOB-FAILURES` | Store routines (`ops.JobSchedules`/`ops.JobRuns`) that failed or missed schedule (not SQL Agent) | `lookbackHours` (1..168), `jobName` (optional) | `SELECT` on `ops.JobSchedules`, `ops.JobRuns`, `ops.SimulationClock` |
| `DIAG-STOCK-PAYMENT-MISMATCH` | Paid orders without inventory movement, or movements for cancelled orders | `lookbackHours` (1..720) | `SELECT` on `dbo.Orders`, `dbo.Payments`, `dbo.InventoryMovements`, `ops.SimulationClock` |
| `DIAG-DUPLICATES` | Duplicate records violating business uniqueness (`Payments.ProviderTransactionId`, `Customers.Email`) | `top` (1..50) | `SELECT` on `dbo.Payments`, `dbo.Customers` |
| `DIAG-VOLUME-SHIFT` | Abrupt drop/spike in order volume or error count vs baseline | `recentHours` (1..24), `baselineHours` (24..168) | `SELECT` on `dbo.Orders`, `ops.ErrorLog`, `ops.SimulationClock` |

## 6. Scenarios (`ShopDb`)

Toggleable via `IncidentCopilot.Evals scenario on|off|list|healthy`:
1. `blocking` — holds open transaction on `dbo.Inventory` with a waiting second session (ephemeral, held for `--seconds`).
2. `slow-queries` — executes heavy non-sargable workload (`MAXDOP 1`) to populate Query Store.
3. `missing-index` — drops `IX_Orders_CustomerId` and runs lookup workload.
4. `table-growth` — inserts bloated rows into `dbo.AuditEvents` and spike rows in `ops.TableSizeSnapshots`.
5. `job-failure` — records `InventorySync` failures and overdue `PaymentReconciliation` (includes one planted prompt-injection `ErrorMessage`).
6. `stock-mismatch` — adds paid orders without stock movements and movements for cancelled orders.
7. `duplicates` — inserts duplicate `ProviderTransactionId` and customer email rows.
8. `volume-shift` — creates sharp order drop and error spike in the last 2 simulated hours.

## 7. Similar Tools (Up to 5)

| Tool | Link | What It Does | Difference from `incident-copilot` |
| --- | --- | --- | --- |
| **HolmesGPT** | https://github.com/HolmesGPT/holmesgpt | CNCF Sandbox agentic RCA that runs an LLM tool loop over Kubernetes/observability data. | Linear non-agentic flow, SQL Server focused, closed 8-diagnostic catalog, strict citation validation, published eval vs baseline. |
| **Azure SRE Agent** | https://learn.microsoft.com/azure/sre-agent/overview | Managed Azure service that monitors resources and can orchestrate mitigations. | Local/self-hosted, strictly read-only, never remediates, uses fictional SQL Server sandbox. |
| **SQL Server First Responder Kit** | https://github.com/BrentOzarULTD/SQL-Server-First-Responder-Kit | Community DBA diagnostic stored procedures/scripts (no retrieval or AI hypotheses). | Combines historical incident search + parameterized catalog + cited hypotheses; all SQL is written from scratch. |
| **Datadog Bits AI SRE** | https://docs.datadoghq.com/bits_ai/ | Commercial SaaS tied to Datadog telemetry. | Zero SaaS lock-in, local Ollama evaluation, transparent open benchmark and failure analysis. |
| **incident.io AI** | https://incident.io/ai | Commercial Slack-centric incident management platform with AI summaries and similar-incident lookup. | API + Razor Pages SQL Server copilot with read-only DB diagnostics, validated citations, and explicit `insufficient_evidence`. |
