# Status do Projeto

Última atualização: 2026-12-25 (Sprint 2 concluído).

## Progresso dos Sprints

| Sprint | Nome | Estado | Tag | Evidência |
| --- | --- | --- | --- | --- |
| 0 | Fundação | Concluído | `sprint-0` | [sprint-0.txt](evidence/sprint-0.txt) |
| 1 | Loja e problemas plantados | Concluído | `sprint-1` | [sprint-1.txt](evidence/sprint-1.txt) |
| 2 | Diagnósticos | Concluído | `sprint-2` | [sprint-2.txt](evidence/sprint-2.txt) |
| 3 | Incidentes parecidos | Em andamento | — | — |
| 4 | Análise com IA | Pendente | — | — |
| 5 | Avaliação | Pendente | — | — |
| 6 | API, tela e observabilidade | Pendente | — | — |
| 7 | Fechamento | Pendente | — | — |

## Ambiente Verificado

- SO: Windows (PowerShell 5.1)
- Docker: 28.3.3 (Linux engine, 8 GB RAM, 12 CPUs) — contêineres `taverna-*` intocados.
- Imagem `mcr.microsoft.com/mssql/server:2025-latest`: puxada e validada via Testcontainers.
- Porta `14333`: livre.
- Disco livre: C: 24,9 GB, F: 140,7 GB, E: 250,1 GB.
- Ollama: 0.34.0 com `gemma3:12b` e `gemma3:4b` em `E:\Ollama\models` (GPU RTX 4070 Ti SUPER 16 GB).
- SDK .NET 10: `10.0.405` instalado localmente em `.\.dotnet\` (sistema tinha apenas 9.0.203).

## Próximo Passo Exato

Iniciar o **Sprint 3**: implementar `Bm25Index`, `RankFusion` (RRF `k=60`), `TextOverlap.SharedShingles`, `RetrievalMetrics`, criar `data/incidents.json` (60 incidentes fictícios) e `data/retrieval-queries.json` (30 consultas), baixar `nomic-embed-text` no Ollama e pré-computar embeddings em `data/embeddings/*.json`, adicionar `VECTOR(768)` em `CopilotDb`, rodar benchmark texto vs vetor vs híbrido e registrar `docs/adr/0004-retrieval-mode.md`.
