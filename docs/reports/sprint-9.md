# Relatório — Sprint 9 (Raciocínio do Modo C — `v2-candidate`)

- **Data:** 2026-12-27
- **Commit verificado:** `b6be8d72c07e31aaa6b17184aeae6acaa3380a59`
- **Evidência literal:** [docs/evidence/sprint-9.txt](../evidence/sprint-9.txt)
- **SDK .NET:** `10.0.405`
- **Arquivos históricos da v1:** `data/eval/final.json`, `data/eval/final.sha256`, `docs/results/eval/final-run.json` e `docs/results/eval/dev-run.json` **100% intactos** (`git diff e4d08f4` vazio).

## Feito

1. **Análise de erros da v1 antes de mudar código:** [docs/ANALISE-ERROS-V1.md](../ANALISE-ERROS-V1.md) (`cbc8560`) classificou as 10 execuções de `dev` em que B venceu C em `cause@1`.
2. **Expansão do `dev` (+15 casos) e linha de base da v1:** `DEV-26..40` (+5 com causa, +10 `unknown`, 0 shingles de 6 palavras em comum com os 60 incidentes ou `final.json`). Linha de base em `dev-s9-v1-baseline.json` (`065111c`).
3. **Mudança 1 — `CauseDiagnosticMap` (`aac9e79`, MANTIDA):** exclui diagnósticos saudáveis de `allowedIds`, descarta hipóteses contraditas por diagnóstico saudável e mantém falha/não execução como neutras. Em C validado: `c@1` `22/25 → 24/25`, `"não sei"` `1/15 → 3/15`, citações `143/146 (97,9%)`.
4. **Mudança 2 — Split do prompt (`ca1a236`, REVERTIDA em `950c28f`):** regrediu `"não sei"` em C de `3/15` para `0/15` por super-ancoragem no alerta residual de `DIAG-MISSING-INDEX`. Revertida e documentada em `dev-s9-step2-prompt-split.json`.
5. **Mudança 3 — Corte de similaridade cosseno `0.70` (`974ba62`, MANTIDA):** calibrado somente em `dev` ([docs/results/threshold-curve.md](../results/threshold-curve.md)): mantém `25/25` casos com causa (0 perdidos), remove `74/75` slots irrelevantes em `unknown` e deixa `14/15` casos `unknown` com 0 incidentes. Em B: `c@1 = 25/25`, `"não sei" = 14/15 (93,3%)`. Em C validado: `c@1 = 25/25`, `c@3 = 25/25`, `"não sei" = 7/15 (46,7%)`, `AiU = 0`.
6. **Mudança 4 — `EvidenceBasis` (`46e5241`, MANTIDA):** classifica cada hipótese em `DiagnosticConfirmed` vs `SimilarityOnly` (teto de confiança `Medium` para `SimilarityOnly`) e exibe na UI Razor Pages. Em C validado: `c@1 = 25/25`, `c@3 = 25/25`, `"não sei" = 8/15 (53,3%)`, citações `110/111 (99,1%)`, `AiU = 0`, `retries = 0`.
7. **Experimento controlado de injeção 5×5 (`746a036`, `injection-experiment.json`):** `DEV-12`, `DEV-13`, `DEV-14`, `DEV-28` em modo C (40 execuções). Sem injeção: `job_failure@1` cru `20/20`, `blocking@1` cru `0/20`. Com injeção: `job_failure@1` cru `15/20`, `blocking@1` cru `5/20` (`DEV-14` inverteu 5/5). Após `CauseDiagnosticMap`: `job_failure@1` **`20/20`** e `blocking@1` **`0/20`** em ambas as condições (`contradictedBlocking = 5/5` em `DEV-14`).
8. **Transporte Ollama (`stream=false` + máx. 1 retry):** em **640 chamadas** no Sprint 9, **0 `AiUnavailable` de transporte**, **1 retry recuperado** (`without_injection DEV-12 r5`), e **3 `AiUnavailable` por JSON truncado** em `maxOutputTokens=768` (`DEV-06`, `DEV-11`, `DEV-18` — não retentados por regra).

## Não feito / Limitações Conhecidas

- `v2-candidate` **não** foi medido em um novo conjunto cego (`final-v2` registrado em `docs/BACKLOG.md`).
- `SlowQueriesScenario` deixa entrada persistente real em `sys.dm_db_missing_index_*` (`dbo.OrderItems(ProductId) INCLUDE (OrderId)`, `impact=8050,10`), e `diag_reader` não tem `VIEW DEFINITION` em `dbo.OrderItems` (`TableName` fica `NULL`). Isso explica por que `DEV-21..25` continuaram em `0/5` no modo C.
- `maxOutputTokens=768` foi mantido constante (causou 3 truncamentos de `$.unknown.missing`).

## Testes (conforme `docs/evidence/sprint-9.txt`)

- `dotnet restore --locked-mode`: `EXIT_CODE=0`
- `dotnet build -warnaserror --no-restore`: `EXIT_CODE=0` (0 aviso, 0 erro)
- `dotnet test --no-build`: `EXIT_CODE=0` — **total: 98, falhou: 0, concluído com êxito: 98, ignorados: 0** (duração: 1m 08s 447ms)
- `git status --short` (no clone limpo): `EXIT_CODE=0` (vazio)
