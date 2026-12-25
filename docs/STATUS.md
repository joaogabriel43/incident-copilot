# Status do Projeto

Última atualização: 2026-12-25 (Pausado aguardando reinício do Docker Desktop pelo João).

## Progresso dos Sprints

| Sprint | Nome | Estado | Tag | Evidência |
| --- | --- | --- | --- | --- |
| 0 | Fundação | Concluído | `sprint-0` | [sprint-0.txt](evidence/sprint-0.txt) |
| 1 | Loja e problemas plantados | Concluído | `sprint-1` | [sprint-1.txt](evidence/sprint-1.txt) |
| 2 | Diagnósticos | Concluído | `sprint-2` | [sprint-2.txt](evidence/sprint-2.txt) |
| 3 | Incidentes parecidos | Concluído | `sprint-3` | [sprint-3.txt](evidence/sprint-3.txt) |
| 4 | Análise com IA | Concluído | `sprint-4` | [sprint-4.txt](evidence/sprint-4.txt) |
| 5 | Avaliação | Código pronto; **bloqueado por Docker** (`final` = `NÃO MEDIDO`) | — | Pendente (`verify.ps1 -Sprint 5`) |
| 6 | API, tela e observabilidade | Código e testes sem Docker verdes; **tag pendente** | — | Pendente (`verify.ps1 -Sprint 6`) |
| 7 | Fechamento | `README.md`, `VIDEO.md` e revisão feitos; **tag pendente** | — | Pendente (`verify.ps1 -Sprint 7`) |

## Bloqueio Atual (Parada Conforme `AGENTS.md`)

Durante o `eval dev` do Sprint 5 (após ~58 min em `DEV-20 r2 WithIncidents`), o **Docker Desktop / WSL** travou com:

```text
Error response from daemon: Docker Desktop is unable to start
terminating main distribution: un-mounting data disk: unmounting WSL VHDX: running wslexec: An error occurred while running the command. DockerDesktop/Wsl/CommandTimedOut: c:\windows\system32\wsl.exe --unmount docker_data.vhdx: exit status 1
```

Por respeito aos limites (`AGENTS.md`), **não** mexi no WSL/Docker Desktop global nem nos contêineres `taverna-*`, e **não** criei tags/evidências falsas para os Sprints 5, 6 e 7.

## Próximo Passo Exato (Após Reiniciar o Docker Desktop)

1. Reinicie o Docker Desktop e confirme `docker info`.
2. Suba o banco do projeto: `powershell -ExecutionPolicy Bypass -File scripts/dev-up.ps1`
3. Rode a avaliação com Ollama (`ollama serve` ativo):
   - `.\.dotnet\dotnet.exe run --project src/IncidentCopilot.Evals -- eval dev` (agora com checkpoint incremental em `docs/results/eval/dev-partial.json`)
   - `.\.dotnet\dotnet.exe run --project src/IncidentCopilot.Evals -- eval final` (execução única — verifica `final.sha256`)
4. Atualize `docs/RESULTADOS.md` e a tabela de resultados do `README.md` com os números medidos.
5. Rode `powershell -ExecutionPolicy Bypass -File scripts/verify.ps1 -Sprint 5` (e `-Sprint 6`, `-Sprint 7`), grave os relatórios e crie as tags locais `sprint-5`, `sprint-6`, `sprint-7`.
