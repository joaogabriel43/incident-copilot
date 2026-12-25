# Relatório — Sprint 5 (Avaliação)

- **Data:** 2026-12-25
- **Commit verificado:** `a6685368a4c4aa00e3d5bb817d630c95b2374cec`
- **Evidência literal:** [docs/evidence/sprint-5.txt](../evidence/sprint-5.txt)
- **Resultados completos:** [docs/RESULTADOS.md](../RESULTADOS.md)
- **SDK .NET:** `10.0.405`

## Feito

- Conjuntos de avaliação criados e validados contra vazamento textual (0 shingles de 6 palavras em comum com os 60 incidentes):
  - `data/eval/dev.json`: 25 casos (20 diagnosticáveis + 5 `unknown`), executados 3 vezes cada *(repetições não independentes)*.
  - `data/eval/final.json`: 15 casos (12 diagnosticáveis + 3 `unknown`), **congelado** com `data/eval/final.sha256` (`fb658e95f4e2a043af6f5172b99132feecee2e6fb9ce5399b295e5403816ed8a`) no commit próprio `d665350` antes de rodar qualquer avaliação.
- `ConfidenceInterval.Wilson` e `EvalMetricsCalculator` em `src/IncidentCopilot.Core/Evaluation/`.
- `EvalRunner` em `src/IncidentCopilot.Evals/` com verificação de SHA-256, trava contra reexecução do `final`, alternância automática de cenários (incluindo `blocking` in-process) e checkpoint incremental (`{split}-partial.json`).
- Execução real com Ollama `0.34.0` + `gemma3:12b` (digest `f4031aab637d...`, `temperature=0`, `seed=42`, `maxOutputTokens=768`):
  - **`dev` (n=60 diagnosticáveis, n=15 `unknown`):** A `cause@1 = 45/60 (75,0%)`, B `57/60 (95,0%)`, C `49/60 (81,7%)`; `"não sei"` A `11/15`, B `0/15`, C `0/15`; citações B `281/281`, C `348/348`.
  - **`final` congelado (n=12 diagnosticáveis, n=3 `unknown`):** A `cause@1 = 8/12 (66,7%)`, B `9/12 (75,0%)`, C `10/12 (83,3%)`; `"não sei"` A `3/3`, B `0/3`, C `0/3`; citações B `49/49`, C `56/57 (98,2%)`.
- `docs/RESULTADOS.md` publicado com contagens absolutas, intervalos de Wilson 95%, latência p50/p95 e seção obrigatória **"Onde o sistema erra"** (prompt injection em `DEV-13`/`DEV-14`, viés de ancoragem em `unknown`, quedas de stream do `OllamaSharp`, distração por diagnósticos secundários e rejeição real de citação fora de contexto em `FIN-07`).

## Não feito / Limitações

- Não foi feita rodada extra de ajuste de prompt no `dev` (opção deliberada para preservar o tempo total e publicar os resultados honestos da primeira execução completa + `final` congelado).
- Com `n = 12` no conjunto `final`, os intervalos de confiança de Wilson 95% se sobrepõem amplamente; o resultado não permite afirmar superioridade estatística de C sobre B.

## Desvios e Ajustes Técnicos

- Uma primeira tentativa de `eval dev` foi interrompida em `DEV-20 r2` por queda do Docker Desktop / WSL. Após o Docker voltar, o `eval dev` e o `eval final` foram executados integralmente com checkpoint incremental.

## Riscos

- Quedas de stream do `OllamaSharp` (`did not yield an item with Done=true`) afetaram 3/75 execuções no `dev` (C) e 4/45 execuções no `final` (A/B/C), degradando para `ai_unavailable`.
- Viés de ancoragem zerou o recall de `"não sei"` em B e C (`0/15` dev, `0/3` final).

## Testes (conforme `docs/evidence/sprint-5.txt`)

- `dotnet restore --locked-mode`: `EXIT_CODE=0`
- `dotnet build -warnaserror --no-restore`: `EXIT_CODE=0` (0 aviso, 0 erro)
- `dotnet test --no-build`: `EXIT_CODE=0` — **total: 80, falhou: 0, concluído com êxito: 80, ignorados: 0** (duração: 1m 40s 881ms)
- `git status --short` (no clone limpo): `EXIT_CODE=0` (vazio)
