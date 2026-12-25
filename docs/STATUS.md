# Status do Projeto

Última atualização: 2026-12-25 (Sprint 0 em andamento).

## Progresso dos Sprints

| Sprint | Nome | Estado | Tag | Evidência |
| --- | --- | --- | --- | --- |
| 0 | Fundação | Em andamento | — | — |
| 1 | Loja e problemas plantados | Pendente | — | — |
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
- SDK .NET 10: sendo instalado localmente em `.\.dotnet\` (sistema tinha apenas 9.0.203).

## Próximo Passo Exato

Finalizar scaffold da solução .NET 10, rodar `scripts/verify.ps1 -Sprint 0`, escrever `docs/reports/sprint-0.md`, commitar evidência e criar tag `sprint-0`. Depois iniciar o Sprint 1 (`ShopDb`, seeder e 8 cenários).
