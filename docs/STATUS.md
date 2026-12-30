# Status do Projeto

Última atualização: 2026-12-30 (**Ollama desligado não causa mais HTTP 500; versão `v2.2`**).

## Progresso dos Sprints

| Sprint | Nome | Estado | Tag | Evidência |
| --- | --- | --- | --- | --- |
| 0 | Fundação | Concluído | `sprint-0` | [sprint-0.txt](evidence/sprint-0.txt) |
| 1 | Loja e problemas plantados | Concluído | `sprint-1` | [sprint-1.txt](evidence/sprint-1.txt) |
| 2 | Diagnósticos | Concluído | `sprint-2` | [sprint-2.txt](evidence/sprint-2.txt) |
| 3 | Incidentes parecidos | Concluído | `sprint-3` | [sprint-3.txt](evidence/sprint-3.txt) |
| 4 | Análise com IA | Concluído | `sprint-4` | [sprint-4.txt](evidence/sprint-4.txt) |
| 5 | Avaliação | Concluído | `sprint-5` | [sprint-5.txt](evidence/sprint-5.txt) |
| 6 | API, tela e observabilidade | Concluído | `sprint-6` | [sprint-6.txt](evidence/sprint-6.txt) |
| 7 | Fechamento | Concluído | `sprint-7` | [sprint-7.txt](evidence/sprint-7.txt) |
| 8 | Medição e segurança | Concluído | `sprint-8` | [sprint-8.txt](evidence/sprint-8.txt) |
| 9 | Raciocínio do modo C | Concluído | `sprint-9` / `v2-candidate` | [sprint-9.txt](evidence/sprint-9.txt) |
| 10 | Isolamento, grupos e freeze `v2` | Concluído | `sprint-10` / `v2-frozen` | [sprint-10.txt](evidence/sprint-10.txt) |
| Final v2 | Prova cega única (`40×3×3`) | Concluído | `v2.0` | [v2.0.txt](evidence/v2.0.txt) |
| Pós-auditoria | Setup `CopilotDb`, LICENSE, errata e teste externo | Concluído | `v2.1` | [v2.1.txt](evidence/v2.1.txt) |
| Repositório privado | Limpeza de documentação e envio da `main` e das tags | Concluído, sem CI | `v2.1.1` | — |
| Repositório público | Publicação e CI no Linux (107 testes) | Concluído | `v2.1.2` | [execução do CI](https://github.com/joaogabriel43/incident-copilot/actions/runs/52840319186) |
| Ollama desligado | Busca reserva por texto na API (115 testes) | Concluído | `v2.2` | [v2.2.txt](evidence/v2.2.txt) |

## Próximo Passo Exato

**ENCERRADO na versão `v2.2`.** A tag só é criada depois do CI verde no commit. O caminho com busca reserva não foi avaliado. O CI não chama o Ollama nem repete a avaliação. `final-v2-run.json` e `docs/PLANO-FINAL-V2.md` permanecem intactos desde `v2.0`.
