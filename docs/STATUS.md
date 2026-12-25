# Status do Projeto

Última atualização: 2026-12-25 (Sprint 4 concluído).

## Progresso dos Sprints

| Sprint | Nome | Estado | Tag | Evidência |
| --- | --- | --- | --- | --- |
| 0 | Fundação | Concluído | `sprint-0` | [sprint-0.txt](evidence/sprint-0.txt) |
| 1 | Loja e problemas plantados | Concluído | `sprint-1` | [sprint-1.txt](evidence/sprint-1.txt) |
| 2 | Diagnósticos | Concluído | `sprint-2` | [sprint-2.txt](evidence/sprint-2.txt) |
| 3 | Incidentes parecidos | Concluído | `sprint-3` | [sprint-3.txt](evidence/sprint-3.txt) |
| 4 | Análise com IA | Concluído | `sprint-4` | [sprint-4.txt](evidence/sprint-4.txt) |
| 5 | Avaliação | Em andamento | — | — |
| 6 | API, tela e observabilidade | Pendente | — | — |
| 7 | Fechamento | Pendente | — | — |

## Ambiente Verificado

- SO: Windows (PowerShell 5.1)
- Docker: 28.3.3 (Linux engine, 8 GB RAM, 12 CPUs) — contêineres `taverna-*` intocados.
- Imagem `mcr.microsoft.com/mssql/server:2025-latest`: validada via Testcontainers incluindo `VECTOR(768)` e `AnalysisPipeline` ponta a ponta.
- Porta `14333`: livre.
- Disco livre: C: 24,9 GB, F: 140,7 GB, E: 250,1 GB.
- Ollama: 0.34.0 com `nomic-embed-text:latest`, `gemma3:4b` e `gemma3:12b` em `E:\Ollama\models` (GPU RTX 4070 Ti SUPER 16 GB).
- SDK .NET 10: `10.0.405` instalado localmente em `.\.dotnet\` (sistema tinha apenas 9.0.203).

## Próximo Passo Exato

Iniciar o **Sprint 5 (Avaliação)**: criar `data/eval/dev.json` (25 casos, 5 `unknown`) e `data/eval/final.json` (15 casos, 3 `unknown`), testar zero overlap de 6-word shingles contra os 60 incidentes, **congelar `final.json` + `final.sha256` em commit próprio antes de qualquer ajuste de prompt**, implementar `ConfidenceInterval.Wilson`, executar A/B/C com Ollama (`gemma3:12b`, dev 3× por caso, final 1× ao final) e publicar `docs/RESULTADOS.md` com a seção obrigatória "Onde o sistema erra".
