# Relatório — Sprint 4 (Análise com IA)

- **Data:** 2026-12-25
- **Commit verificado:** `71e83c57e49ecc0aac3cf374df3a035e61a99680`
- **Evidência literal:** [docs/evidence/sprint-4.txt](../evidence/sprint-4.txt)
- **SDK .NET:** `10.0.405`

## Feito

- `CitationValidator.Validate` (`src/IncidentCopilot.Core/Analysis/CitationValidator.cs`): comparação ordinal sensível a maiúsculas/minúsculas, deduplicação na ordem de aparição, rejeição de vazios/inexistentes em `RejectedCitations`, descarte de hipóteses sem citação válida e limite de 3 hipóteses.
- `PromptBuilder` (`src/IncidentCopilot.Core/Analysis/PromptBuilder.cs`):
  - Prompts separados para planejamento (chamada #1) e hipóteses (chamada #2), suportando os modos `DescriptionOnly` (A), `WithIncidents` (B) e `Full` (C).
  - Todo dado não confiável (descrição, incidentes recuperados, linhas/erros do banco) vai serializado em JSON dentro de `<untrusted_data>...</untrusted_data>` na mensagem do usuário — nunca no system prompt.
  - `StripMarkdownCodeFences` para tolerar modelos locais que embrulhem JSON em blocos markdown.
- `AnalysisPipeline` linear (9 etapas): validação da descrição (20..4000), busca top 5 (padrão `vector` do ADR-0004), planejamento (até 4 diagnósticos), validação de IDs/parâmetros (descartando inválidos em `DroppedDiagnostics` e usando fallback de `relatedDiagnostics` se o planner falhar), execução com `IDiagnosticRunner`, geração de hipóteses (com `RawRankedCauseCodes` pré-validação para comparação justa no Sprint 5), validação de citações, regra `insufficient_evidence` / `ai_unavailable` e persistência via `IAnalysisStore`.
- Persistência e provedores em `IncidentCopilot.Infrastructure`:
  - Tabelas `Analyses` e `LlmUsage` em `CopilotDbContext` + `EfAnalysisStore` e `EfLlmUsageLedger`.
  - `BudgetGuardChatClient : DelegatingChatClient` (verifica teto antes da chamada e grava uso real depois).
  - `AiProviderRegistration`: `Ollama` via `OllamaSharp` e `OpenAI` bloqueado no startup sem `Ai:Paid:Enabled=true`, `BudgetUsd > 0` e chave via env/user-secrets.
- Testes com `FakeChatClient` scriptado (`AnalysisUnitTests` e `AnalysisIntegrationTests` com Testcontainers):
  - Caminho feliz, resposta JSON inválida no planner (fallback) e na hipótese (`ai_unavailable`), timeout da IA (`ai_unavailable` preservando incidentes + diagnósticos + aviso), diagnóstico inexistente e parâmetro fora da faixa descartados, citação inventada removida / hipótese descartada, `"não sei"` (`insufficient_evidence`), `BudgetGuardChatClient`, bloqueio do provedor pago e **prompt injection tanto na descrição quanto vindo de `ops.JobRuns.ErrorMessage` no SQL Server 2025 real**.

## Não feito (escopo dos próximos sprints)

- Conjunto de avaliação 25/15 congelado com hash e execução com Ollama local `gemma3:12b` (Sprint 5).
- Endpoints `POST /api/analyses`, `GET /api/analyses/{id}`, rate limiting, Razor Pages e OpenTelemetry (Sprint 6).

## Desvios e Observações

- Nenhuma chamada real à API paga foi realizada; `OpenAI` permanece desligado por padrão e validado por teste unitário.

## Riscos

- No Sprint 5, modelos locais (`gemma3:12b` / `gemma3:4b`) podem ocasionalmente emitir JSON malformado ou perder citações válidas; o pipeline já trata ambos os casos com `ai_unavailable` e `insufficient_evidence`.

## Testes (conforme `docs/evidence/sprint-4.txt`)

- `dotnet restore --locked-mode`: `EXIT_CODE=0`
- `dotnet build -warnaserror --no-restore`: `EXIT_CODE=0` (0 aviso, 0 erro)
- `dotnet test --no-build`: `EXIT_CODE=0` — **total: 65, falhou: 0, concluído com êxito: 65, ignorados: 0** (duração: 1m 04s 119ms)
- `git status --short` (no clone limpo): `EXIT_CODE=0` (vazio)
