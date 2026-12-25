# Status do Projeto

Última atualização: 2026-12-25 (Sprint 0 concluído).

## Progresso dos Sprints

| Sprint | Nome | Estado | Tag | Evidência |
| --- | --- | --- | --- | --- |
| 0 | Fundação | Concluído | `sprint-0` | [sprint-0.txt](evidence/sprint-0.txt) |
| 1 | Loja e problemas plantados | Em andamento | — | — |
| 2 | Diagnósticos | Pendente | — | — |
| 3 | Incidentes parecidos | Pendente | — | — |
| 4 | Análise com IA | Pendente | — | — |
| 5 | Avaliação | Pendente | — | — |
| 6 | API, tela e observabilidade | Pendente | — | — |
| 7 | Fechamento | Pendente | — | — |

## Ambiente Verificado

- SO: Windows (PowerShell 5.1)
- Docker: 28.3.3 (Linux engine, 8 GB RAM, 12 CPUs) — contêineres `taverna-*` intocados.
- Porta `14333`: livre.
- Disco livre: C: 24,9 GB, F: 140,7 GB, E: 250,1 GB.
- Ollama: 0.34.0 com `gemma3:12b` e `gemma3:4b` em `E:\Ollama\models` (GPU RTX 4070 Ti SUPER 16 GB).
- SDK .NET 10: `10.0.405` instalado localmente em `.\.dotnet\` (sistema tinha apenas 9.0.203).

## Próximo Passo Exato

Iniciar o **Sprint 1**: criar `db/shop/001-schema.sql` (com Query Store ligado e `ops.SimulationClock`), implementar `ShopDbInstaller`, `ShopDbSeeder` (`Random(42)` + `SqlBulkCopy`), os 8 cenários idempotentes em `Infrastructure/Scenarios`, subcomandos no `IncidentCopilot.Evals` (`setup`, `seed`, `scenario`) e testes de integração com Testcontainers (SQL Server 2025).
