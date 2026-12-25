# ADR-0003: Parameterized Diagnostic Catalog and Untrusted-Data Boundary

- **Status:** Proposed
- **Date:** 2026-12-25

## Context

`incident-copilot` runs diagnostic queries against `ShopDb` (SQL Server 2025) based on incident descriptions and database state. Both incident descriptions (from callers or historical incident rows) and database values (e.g., error messages in `ops.JobRuns`) are **untrusted input** that may contain prompt-injection attempts.

Project decisions forbid LLM-generated SQL, require a read-only database login with time/row limits and audit logging, require prompt-injection handling tested in code, and require rejecting any hypothesis citation that does not exist in the current analysis.

## Decision

Implement **defense in depth** across seven independent layers:

1. **Fixed diagnostic catalog:** Exactly 10 read-only diagnostic queries live as embedded `.sql` files in `IncidentCopilot.Diagnostics`, versioned alongside their C# metadata (`IDiagnostic`), typed parameter definitions, and strict range/existence validators. The model picks only a catalog ID and typed parameters.
2. **Code-level whitelist and parameterization:** Unrecognized diagnostic IDs and out-of-range parameters are rejected and logged before SQL execution. Parameters are bound exclusively via `SqlParameter` (never string-interpolated). Static unit tests assert that embedded diagnostic `.sql` files contain no DML/DDL keywords.
3. **Least-privilege SQL login (`diag_reader`):** Granted `db_datareader` on `ShopDb`, `VIEW DATABASE PERFORMANCE STATE`, and `VIEW SERVER PERFORMANCE STATE`, with explicit `DENY INSERT, UPDATE, DELETE, EXECUTE, ALTER`. Integration tests prove write/DDL/exec attempts fail.
4. **Execution guardrails:** Default command timeout 5 s (max 15 s), `SET LOCK_TIMEOUT 2000`, `READ UNCOMMITTED` isolation, `TOP (@maxRows)` in SQL, reader hard-stop at 200 rows (`truncated = true`), and string cell truncation at 1 KB.
5. **Before/after audit log:** Each run inserts a row into `CopilotDb.dbo.DiagnosticRuns` *before* execution (so crashes/timeouts remain traceable) and updates it *after* with status, duration, row count, truncation flag, and error details.
6. **Untrusted-data prompt contract:** Untrusted strings (incident description, retrieved incident fields, diagnostic row values) are JSON-encoded inside explicit `<untrusted_data>` blocks in user messages and are **never** interpolated into system prompts.
7. **Post-generation citation validation:** `CitationValidator` verifies every cited ID against the exact set of retrieved `INC-####` IDs and executed `DIAG-*` IDs for *this* analysis (ordinal, case-sensitive). Invalid citations are stripped and recorded in `rejectedCitations`; any hypothesis left with zero valid citations is dropped.

Because all critical invariants live in code and SQL permissions, a successful prompt injection can at worst influence the narrative of a hypothesis while citing real evidence—it cannot run arbitrary SQL, bypass limits, or invent citations.

## Alternatives Considered

| Alternative | Why Rejected |
| --- | --- |
| **LLM-generated SQL (Text-to-SQL) with AST/parser validation** | Extremely hard to prove safe against subtle SQL features, side-channel functions, or resource-exhausting reads (even a valid `SELECT` can DoS SQL Server via cross joins or heavy scans). Also violates the closed project decision. |
| **Stored procedures with `EXECUTE` grant for `diag_reader`** | SQL Server ownership chaining allows a `dbo`-owned stored procedure to read or modify objects beyond the caller's permissions, widening the blast radius. It also couples diagnostic logic to DB deployment scripts instead of keeping queries versioned and statically scanned with application code. |
| **EF Core LINQ for diagnostics** | Most diagnostic queries target SQL Server DMVs (`sys.dm_*`) and Query Store views that are not cleanly modeled in EF Core, and generated SQL is less transparent to review, tune, and audit than explicit parameterized `.sql` files. |

## Consequences

- **Positive:** Strict security boundary verified by both unit tests (SQL keyword scan, prompt placement, citation rejection) and Testcontainers integration tests (`diag_reader` permission denials).
- **Positive:** Predictable query plans and resource footprint under concurrent or adversarial input.
- **Negative:** Granting `VIEW SERVER PERFORMANCE STATE` allows `diag_reader` to see query text from other sessions in DMVs. This is documented and acceptable inside the fictional `BrightCart` sandbox, and would require tighter review in production.
- **Negative:** Adding a new diagnostic requires a code change and PR (intentional trade-off favoring safety over flexibility).

## Revisit When

- An operator needs read-only diagnostics on a shared multi-tenant production SQL Server where cross-session query text exposure via server-level DMVs is unacceptable.
