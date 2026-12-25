# ADR-0002: AI Behind Microsoft.Extensions.AI With a Linear Pipeline

- **Status:** Accepted
- **Date:** 2026-12-25

## Context

`incident-copilot` needs LLM calls to: (1) choose up to 4 diagnostics from the closed catalog, and (2) produce up to 3 ranked root-cause hypotheses with citations (or `insufficient_evidence`).

Closed decisions require:
- `Microsoft.Extensions.AI` with three providers: fake (tests), local Ollama (evaluation), and a paid provider wired as configuration only (disabled by default).
- No Semantic Kernel.
- No agent framework (the workflow is linear).
- Graceful degradation if AI fails (still return similar incidents and diagnostics with a warning).

## Decision

1. Depend only on `Microsoft.Extensions.AI` abstractions (`IChatClient` and `IEmbeddingGenerator<string, Embedding<float>>`) inside `IncidentCopilot.Core`.
2. Wire three providers in `IncidentCopilot.Infrastructure`:
   - **Fake/scripted `IChatClient`** inside test projects for deterministic unit/integration/security tests.
   - **Local Ollama** via `OllamaSharp` (`OllamaApiClient` natively implements `IChatClient` and `IEmbeddingGenerator`, replacing the deprecated `Microsoft.Extensions.AI.Ollama` package).
   - **Paid provider** via `Microsoft.Extensions.AI.OpenAI`, disabled by default and guarded by startup validation (`Ai:Paid:Enabled=true` and `Ai:Paid:BudgetUsd>0` required) plus `BudgetGuardChatClient : DelegatingChatClient` backed by `CopilotDb.dbo.LlmUsage`.
3. Implement a **linear, non-agentic pipeline** in application code with **no tool calling**:
   - Step 1: validate input → Step 2: retrieve top 5 similar incidents → Step 3: Call #1 (`DiagnosticPlanner`, structured output, max 4 diagnostics) → Step 4: validate IDs/params → Step 5: execute diagnostics → Step 6: Call #2 (`HypothesisGenerator`, structured output, max 3 hypotheses or `insufficient_evidence`) → Step 7: `CitationValidator` → Step 8: fallback rule → Step 9: persist.
4. Graceful fallback when AI fails:
   - If planning fails, select the union of `relatedDiagnostics` from the top retrieved incidents (max 4).
   - If hypothesis generation fails or times out, return status `ai_unavailable` containing the retrieved incidents, executed diagnostics, and a warning.

## Alternatives Considered

| Alternative | Why Rejected |
| --- | --- |
| **Semantic Kernel** | Explicitly excluded by closed decision 3. |
| **Microsoft Agent Framework** | Designed for multi-turn/autonomous/multi-agent workflows. Our pipeline is strictly linear and stateless; adding a framework adds unnecessary complexity. |
| **Tool-calling loop (`FunctionInvokingChatClient`)** | Lets the model decide loop count and call sequence, increasing cost/latency unpredictability and prompt-injection blast radius. |
| **Direct provider SDK calls in Core** | Couples business logic and tests to Ollama/OpenAI HTTP clients and breaks offline testing. |

## Consequences

- **Positive:** Bounded cost and latency (exactly 2 chat calls per analysis).
- **Positive:** Clean middleware composition (`DelegatingChatClient` for budget guard and OpenTelemetry tracing).
- **Positive:** Offline, deterministic test suite with zero paid calls.
- **Negative:** No multi-round follow-up diagnostic execution within a single request.
