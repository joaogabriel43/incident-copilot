# Status do Projeto

Última atualização: 2026-12-25 (Sprint 1 concluído).

## Progresso dos Sprints

| Sprint | Nome | Estado | Tag | Evidência |
| --- | --- | --- | --- | --- |
| 0 | Fundação | Concluído | `sprint-0` | [sprint-0.txt](evidence/sprint-0.txt) |
| 1 | Loja e problemas plantados | Concluído | `sprint-1` | [sprint-1.txt](evidence/sprint-1.txt) |
| 2 | Diagnósticos | Em andamento | — | — |
| 3 | Incidentes parecidos | Pendente | — | — |
| 4 | Análise com IA | Pendente | — | — |
| 5 | Avaliação | Pendente | — | — |
| 6 | API, tela e observabilidade | Pendente | — | — |
| 7 | Fechamento | Pendente | — | — |

## Ambiente Verificado

- SO: Windows (PowerShell 5.1)
- Docker: 28.3.3 (Linux engine, 8 GB RAM, 12 CPUs) — contêineres `taverna-*` intocados.
- Imagem `mcr.microsoft.com/mssql/server:2025-latest`: puxada e validada via Testcontainers (~31s com seed de 120k pedidos).
- Porta `14333`: livre.
- Disco livre: C: 24,9 GB, F: 140,7 GB, E: 250,1 GB.
- Ollama: 0.34.0 com `gemma3:12b` e `gemma3:4b` em `E:\Ollama\models` (GPU RTX 4070 Ti SUPER 16 GB).
- SDK .NET 10: `10.0.405` instalado localmente em `.\.dotnet\` (sistema tinha apenas 9.0.203).

## Próximo Passo Exato

Iniciar o **Sprint 2**: implementar `DiagnosticParameters.Validate`, os 8 diagnósticos SQL embutidos (`DIAG-*`) com interpretadores em C#, `CopilotDbContext` (`DiagnosticRuns` audit), `DiagnosticRunner` com `diag_reader`/guardrails/auditoria antes-e-depois, `GET /api/diagnostics`, testes unitários (incluindo scan estático anti-DML/DDL) e testes de integração (detecção, saudável sem alarme, escrita negada, timeout, lock timeout e row cap). Após tag `sprint-2`, retornar ao planejamento para revisão de checkpoint.
