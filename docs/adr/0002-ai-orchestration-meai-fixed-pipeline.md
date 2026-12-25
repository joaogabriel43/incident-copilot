# ADR-0002: AI Orchestration with Microsoft.Extensions.AI and a Fixed Two-Call Pipeline

- **Status:** Proposed
- **Date:** 2026-12-25

## Context

The product takes an incident description, retrieves similar incidents, selects and runs read-only diagnostics from a fixed catalog, and returns ranked hypotheses with validated citations (or `insufficient_evidence`).

Project decisions mandate:

- Use `Microsoft.Extensions.AI` for LLM access.
- Do not start new work on Semantic Kernel.
- Adopt Microsoft Agent Framework only if the workflow genuinely requires it, justified in an ADR.
- Multi-agent orchestration is explicitly out of scope.
- Paid API calls must have a strict spending cap enforced in code.

## Decision

1. Use **Microsoft.Extensions.AI** (`IChatClient` and `IEmbeddingGenerator<string, Embedding<float>>`) directly.
2. Implement a **fixed, deterministic two-call pipeline** in application code (`AnalysisPipeline`):
   - **Call 1 (`DiagnosticPlanner`):** structured output (`GetResponseAsync<T>`) selecting up to 4 diagnostic IDs and typed parameters from the catalog.
   - Code validates IDs and parameters, drops invalid entries, and executes approved diagnostics with guardrails and auditing.
   - **Call 2 (`HypothesisGenerator`):** structured output (`GetResponseAsync<T>`) returning ranked hypotheses with citations or an explicit `insufficient_evidence` result.
   - Code validates every citation and applies the unknown-result fallback rule.
3. Do **not** enable model-driven tool calling (`FunctionInvokingChatClient`). Application code controls execution, limits, and retries.
4. Set `Temperature = 0` and fixed `MaxOutputTokens` per call.
5. Wrap the inner `IChatClient` in `BudgetGuardChatClient : DelegatingChatClient` to enforce the spending cap before every call and record actual token usage afterward.

## Alternatives Considered

| Alternative | Why Rejected |
| --- | --- |
| **Microsoft Agent Framework** | Although v1.0 is GA, our workflow is a linear, stateless two-step pipeline with no autonomous loop, durable multi-turn workflow state, or multi-agent handoff. Adding a framework would increase abstraction and learning overhead without solving a real problem here. |
| **Tool-calling loop (`FunctionInvokingChatClient`)** | Lets the model decide how many iterations and tool calls to execute, making latency, cost bounds, prompt-injection blast radius, and deterministic testing harder to control. |
| **Semantic Kernel** | Explicitly excluded by project decisions; Microsoft.Extensions.AI covers our abstraction needs cleanly and Microsoft Agent Framework is the successor to SK for agentic scenarios. |

## Consequences

- **Positive:** Maximum predictability: exactly 2 LLM calls per analysis (bounded cost and latency).
- **Positive:** Straightforward testing with a scripted `FakeChatClient` and clear middleware composition (`DelegatingChatClient` for budget guarding and Phase 5 OpenTelemetry).
- **Positive:** Clear audit trail between planning, validated execution, and hypothesis generation.
- **Negative:** Cannot perform multi-round follow-up diagnostics in a single analysis if initial diagnostic output suggests another check is needed.

## Revisit When

- Phase 4 failure analysis shows a meaningful number of cases failed solely because a single diagnostic round could not follow up on newly discovered symptoms. Even then, evaluate a **bounded second planning round in code** (max 1 extra round) before considering Microsoft Agent Framework.
