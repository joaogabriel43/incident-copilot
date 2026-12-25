# ADR-0001: Closed SQL Diagnostic Catalog and Least-Privilege Execution

- **Status:** Accepted
- **Date:** 2026-12-25

## Context

`incident-copilot` investigates incidents against `ShopDb` (SQL Server 2025) using LLM assistance. Both incident descriptions and database text values (such as `ops.ErrorLog` and `ops.JobRuns` error messages) are **untrusted input** that may contain prompt-injection attempts.

Closed decisions require:
- The model **never** writes or alters SQL.
- Exactly 8 fixed, parameterized diagnostics with code-based interpretation.
- A read-only login with only the permissions those diagnostics actually require.
- Execution time limits, row limits, cell-size caps, and before/after auditing.

## Decision

1. Define a closed catalog of **8 diagnostics** in `IncidentCopilot.Core` (`DIAG-*`), each with:
   - ID, description, and typed parameter schema with strict range validation.
   - Fixed embedded `.sql` file parameterized exclusively via `SqlParameter`.
   - Pure C# interpreter returning `Finding { Severity, Summary, Facts }`.
2. Execute diagnostics only via `DiagnosticRunner` in `IncidentCopilot.Infrastructure` using the restricted login `diag_reader`.
3. Apply execution guardrails on every run:
   - `SET LOCK_TIMEOUT 2000; SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;`
   - Command timeout: 5 s default, 15 s max.
   - `TOP (@maxRows)` in SQL **and** reader hard-stop at 200 rows (`truncated = true`).
   - String cells capped at 1 KB.
   - Audit row inserted into `CopilotDb.dbo.DiagnosticRuns` before running and updated after.
4. Grant `diag_reader` **only** the minimum permissions required (never `db_owner` or broad `db_datareader` on unrelated tables):

| Permission | Scope | Required By |
| --- | --- | --- |
| `SELECT` on `dbo.Orders`, `dbo.Payments`, `dbo.InventoryMovements` | `ShopDb` | `DIAG-STOCK-PAYMENT-MISMATCH`, `DIAG-VOLUME-SHIFT` |
| `SELECT` on `dbo.Payments`, `dbo.Customers` | `ShopDb` | `DIAG-DUPLICATES` |
| `SELECT` on `ops.JobSchedules`, `ops.JobRuns`, `ops.SimulationClock` | `ShopDb` | `DIAG-JOB-FAILURES` |
| `SELECT` on `ops.ErrorLog`, `ops.SimulationClock` | `ShopDb` | `DIAG-VOLUME-SHIFT` |
| `SELECT` on `ops.TableSizeSnapshots`, `ops.SimulationClock` | `ShopDb` | `DIAG-TABLE-GROWTH` |
| `VIEW DATABASE PERFORMANCE STATE` | `ShopDb` | `DIAG-SLOW-QUERIES` (Query Store views) |
| `VIEW SERVER PERFORMANCE STATE` | `server` | `DIAG-BLOCKING` (`sys.dm_exec_requests`, `sys.dm_os_waiting_tasks`, `sys.dm_exec_sql_text`), `DIAG-MISSING-INDEX` (`sys.dm_db_missing_index_*`) |
| `DENY INSERT, UPDATE, DELETE, EXECUTE, ALTER` | `ShopDb` | Defense in depth |

*(Note: exact per-object grants are verified in Sprint 2 integration tests running under `diag_reader`.)*

5. Pass all untrusted strings to the LLM inside JSON-encoded `<untrusted_data>` blocks in user messages — never in the system prompt — and validate every citation in code after generation.

## Alternatives Considered

| Alternative | Why Rejected |
| --- | --- |
| **LLM-generated SQL (Text-to-SQL) with parser validation** | Hard to guarantee safety against resource exhaustion or unintended reads; violates closed decision 4. |
| **Stored procedures with `EXECUTE` grant** | Ownership chaining risks wider privileges than intended and splits diagnostic SQL away from application code/static scanning. |
| **`db_datareader` on all of `ShopDb`** | Grants read access to tables not required by diagnostics (e.g., `dbo.AuditEvents`, `dbo.Products`, `dbo.OrderItems`, `dbo.Inventory`) when explicit per-table `SELECT` works. |
| **EF Core LINQ for diagnostics** | DMVs and Query Store views are not cleanly modeled in EF Core, and raw embedded `.sql` files are easier to review, tune, and statically scan for DML/DDL keywords. |

## Consequences

- **Positive:** Strict, testable security boundary (static `.sql` keyword scan, `diag_reader` denial tests, timeout/lock-timeout/row-cap tests, prompt-injection tests).
- **Negative:** `VIEW SERVER PERFORMANCE STATE` allows `diag_reader` to inspect query text of other sessions in DMVs. Acceptable in the fictional `BrightCart` sandbox; would require tighter review in shared production SQL Server instances.
- **Negative:** Adding a new diagnostic requires a code change and explicit permission update.
