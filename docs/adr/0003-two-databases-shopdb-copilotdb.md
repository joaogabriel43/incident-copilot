# ADR-0003: Two Separate Databases (ShopDb and CopilotDb)

- **Status:** Accepted
- **Date:** 2026-12-25

## Context

The system plays two distinct roles against SQL Server:
1. It **investigates** the simulated BrightCart e-commerce store (read-only diagnostics).
2. It **persists** its own application state (resolved incidents, embeddings, analyses, diagnostic execution audit log, and LLM usage ledger).

Mixing read-only investigation with read-write copilot persistence in a single database weakens the security boundary and complicates resets/scenarios on the simulated store.

## Decision

Host two separate databases inside one SQL Server 2025 Docker container (`incident-copilot`, `127.0.0.1:14333`):

| Database | Role | Login | Permissions |
| --- | --- | --- | --- |
| `ShopDb` | Fictional BrightCart store + planted scenarios | `diag_reader` (runtime diagnostics) | Least-privilege `SELECT` + DMV performance state + explicit DML/DDL/EXEC denies |
| `CopilotDb` | Resolved incidents, embeddings (`vector(768)`), analyses, `DiagnosticRuns` audit, `LlmUsage` ledger | `copilot_app` (runtime API) | `db_datareader` + `db_datawriter` + `db_ddladmin` (for `EnsureCreated` in dev/test only) on `CopilotDb` **only**; no login mapping to `ShopDb` |

Scenario setup/reset scripts (`ShopDbInstaller`, `ShopDbSeeder`, scenario toggles) run separately under the admin connection in `IncidentCopilot.Evals` and integration test fixtures — never under the API runtime logins.

## Alternatives Considered

| Alternative | Why Rejected |
| --- | --- |
| **Single database with separate schemas (`shop.*` and `copilot.*`)** | Easier for a misconfigured permission or script to cross boundaries; resetting/re-seeding `ShopDb` scenarios would risk wiping incident history, analyses, and audit trails. |
| **Two separate SQL Server containers** | Doubles memory overhead (~2-3 GB per container) on an 8 GB Docker engine and slows CI/Testcontainers startup without meaningful extra isolation for a local sandbox. |

## Consequences

- **Positive:** Hard separation between investigated data and audit/history data; `copilot_app` cannot even connect to `ShopDb`, and `diag_reader` cannot tamper with `CopilotDb` audit rows.
- **Positive:** Resetting or rebuilding `ShopDb` scenarios never affects past analyses or `DiagnosticRuns` audit records.
- **Negative:** Two connection strings and two database initialization paths to maintain (handled cleanly by `Evals setup` and compose/Testcontainers fixtures).
- **Negative:** Single SQL Server instance shares CPU/RAM/buffer pool between both databases (acceptable for a local sandbox; documented as a limitation).
