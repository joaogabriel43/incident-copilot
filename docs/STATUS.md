# Status do Projeto

Última atualização: 2026-12-25 (Sprint 3 concluído).

## Progresso dos Sprints

| Sprint | Nome | Estado | Tag | Evidência |
| --- | --- | --- | --- | --- |
| 0 | Fundação | Concluído | `sprint-0` | [sprint-0.txt](evidence/sprint-0.txt) |
| 1 | Loja e problemas plantados | Concluído | `sprint-1` | [sprint-1.txt](evidence/sprint-1.txt) |
| 2 | Diagnósticos | Concluído | `sprint-2` | [sprint-2.txt](evidence/sprint-2.txt) |
| 3 | Incidentes parecidos | Concluído | `sprint-3` | [sprint-3.txt](evidence/sprint-3.txt) |
| 4 | Análise com IA | Em andamento | — | — |
| 5 | Avaliação | Pendente | — | — |
| 6 | API, tela e observabilidade | Pendente | — | — |
| 7 | Fechamento | Pendente | — | — |

## Ambiente Verificado

- SO: Windows (PowerShell 5.1)
- Docker: 28.3.3 (Linux engine, 8 GB RAM, 12 CPUs) — contêineres `taverna-*` intocados.
- Imagem `mcr.microsoft.com/mssql/server:2025-latest`: validada via Testcontainers incluindo tipo nativo `VECTOR(768)` e `EF.Functions.VectorDistance`.
- Porta `14333`: livre.
- Disco livre: C: 24,9 GB, F: 140,7 GB, E: 250,1 GB.
- Ollama: 0.34.0 com `nomic-embed-text:latest`, `gemma3:4b` e `gemma3:12b` em `E:\Ollama\models` (GPU RTX 4070 Ti SUPER 16 GB).
- SDK .NET 10: `10.0.405` instalado localmente em `.\.dotnet\` (sistema tinha apenas 9.0.203).

## Próximo Passo Exato

Iniciar o **Sprint 4**: implementar `CitationValidator`, `PromptBuilder` (blocos `<untrusted_data>` em JSON), `AnalysisPipeline` linear (com fallback do planner e status `ai_unavailable`), `AnalysisEntity`/`LlmUsageEntity`/`EfAnalysisStore`, `BudgetGuardChatClient`, registro de provedores (`Ollama`/`OpenAI` travado por padrão) e testes com `FakeChatClient` (incluindo prompt injection na descrição e em `ops.JobRuns.ErrorMessage` no Testcontainers). Após tag `sprint-4`, retornar ao planejamento para revisão.
