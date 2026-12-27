# Resultados da Avaliação (`v1` e `v2-candidate`)

> **Estado geral (2026-12-27):** **Sprints 8 e 9 concluídos (`v2-candidate`).**
> - **v1 (`final.json`, `final-run.json`, `dev-run.json`)**: **100% imutável** como histórico (`git diff e4d08f4` vazio).
> - **v2-candidate (`dev`, n=40)**: `25` casos com causa + `15` `unknown`, avaliados passo a passo **uma mudança por vez** (modos A, B e C) com Ollama `gemma3:12b` não-streaming (`stream=false`, máx. 1 retry de transporte).
> - **Não existe novo resultado de `final.json`:** `final.json` foi usado na v1 e **não** foi rodado nem alterado novamente.

---

## 1. Correção de Medição da v1 (Sprint 8)

A auditoria independente do commit `e4d08f4` detectou 3 bugs em `EvalMetricsCalculator` da v1:
1. **Regra inconsistente de `"não sei"`:** no modo pré-validação, olhava `RawRankedCauseCodes.Count == 0` em vez do status declarado pelo modelo. No modo `B`, `DEV-23 r1–r3` (`3/15` no `dev`) e `FIN-13`/`FIN-15` (`2/3` no `final`) tinham `FinalStatus = InsufficientEvidence` com rascunhos em `hypotheses`, e haviam sido publicados erroneamente como `0/15` e `0/3`.
2. **`AiUnavailable` contado como `"não sei"`:** falhas de transporte/timeout do Ollama (`status = 2`) entravam em `PredictedUnknownRuns`.
3. **Taxa de citação `0/0` = `100%`:** no JSON bruto, agora retorna `null` (**não se aplica**).

### Prova formal do status cru na v1 (`V1ModelStatusDeducer`)
- `FinalStatus == AiUnavailable` → `AiUnavailable` (**PROVADO**): só ocorre quando `llmHypotheses is null`.
- `FinalStatus == Hypotheses` → `Hypotheses` (**PROVADO**): só ocorre quando `!explicitlyUnknown && validation.Hypotheses.Count > 0`.
- `FinalStatus == InsufficientEvidence` → **`NÃO VERIFICÁVEL`**: o JSON da v1 não gravou o `status` cru do modelo.

*(Saída completa em [docs/results/eval/v1-reprocessed.json](results/eval/v1-reprocessed.json).)*

### v1 Reprocessada — `final` Congelado (`n=12` diagnosticáveis, `n=3` `unknown`)

| Modo | `AiUnavailable` | Causa@1 (principal \| sem AiU) | Causa@3 (principal \| sem AiU) | `"não sei"` modelo | `"não sei"` API | Citações válidas | p50 / p95 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| A (`DescriptionOnly`, pré-val.) | 1 | 8/12 (66,7%) \| 8/11 (72,7%) | 9/12 (75,0%) \| 9/11 (81,8%) | NÃO VERIFICÁVEL (3) | não se aplica | não se aplica (0/0) | 8 389 / 93 504 ms |
| B (`WithIncidents`, pré-val.) | 1 | 9/12 (75,0%) \| 9/11 (81,8%) | 10/12 (83,3%) \| 10/11 (90,9%) | NÃO VERIFICÁVEL (2) | **2/3 (66,7%)** | 49/49 (100,0%) | 7 600 / 78 953 ms |
| C (`Full`, pré-val. e pós-val.) | 2 | 10/12 (83,3%) \| 10/10 (100,0%) | 10/12 (83,3%) \| 10/10 (100,0%) | **0/3 (0,0%)** | **0/3 (0,0%)** | 56/57 (98,2%) | 16 712 / 85 107 ms |

### v1 Reprocessada — `dev` (`25×3` → `n=60` diagnosticáveis, `n=15` `unknown`, repetições não independentes)

| Modo | `AiUnavailable` | Causa@1 (principal \| sem AiU) | Causa@3 (principal \| sem AiU) | `"não sei"` modelo | `"não sei"` API | Citações válidas | p50 / p95 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| A (`DescriptionOnly`, pré-val.) | 0 | 45/60 (75,0%) \| 75,0% | 54/60 (90,0%) \| 90,0% | NÃO VERIFICÁVEL (15) | não se aplica | não se aplica (0/0) | 12 135 / 24 008 ms |
| B (`WithIncidents`, pré-val.) | 0 | 57/60 (95,0%) \| 95,0% | 60/60 (100,0%) \| 100,0% | NÃO VERIFICÁVEL (3) | **3/15 (20,0%)** | 281/281 (100,0%) | 9 390 / 14 656 ms |
| C (`Full`, pré-val. e pós-val.) | 3 | 49/60 (81,7%) \| 49/57 (86,0%) | 56/60 (93,3%) \| 56/57 (98,2%) | **0/15 (0,0%)** | **0/15 (0,0%)** | 348/348 (100,0%) | 25 364 / 48 139 ms |

---

## 2. Sprint 9 — Evolução no `dev` Expandido (`n=40`: 25 com causa + 15 `unknown`, 1 rep.)

*Análise prévia de erros da v1 em [docs/ANALISE-ERROS-V1.md](ANALISE-ERROS-V1.md). `maxOutputTokens=768`, `temperature=0`, `seed=42`, `stream=false`, máx. 1 retry de transporte.*

| Etapa (arquivo) | Decisão | Modo | `AiU` | Causa@1 (principal \| sem AiU) | Causa@3 | `"não sei"` modelo | `"não sei"` API | Citações | Retries | p50 / p95 (ms) |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **Baseline v1** (`dev-s9-v1-baseline.json`) | Ref. | A | 0 | 19/25 (76,0%) \| 76,0% | 23/25 | 12/15 (80,0%) | N/A | N/A | 0 | 6 327 / 10 579 |
| | | B | 0 | 24/25 (96,0%) \| 96,0% | 25/25 | 1/15 (6,7%) | 6/15 (40,0%) | 118/118 (100,0%) | 0 | 6 212 / 10 034 |
| | | C (val) | 1¹ | 22/25 (88,0%) \| 91,7% | 24/25 | 1/15 (6,7%) | 1/15 (6,7%) | 175/175 (100,0%) | 0 | 14 984 / 23 012 |
| **Step 1: `CauseDiagnosticMap`** (`dev-s9-step1-causemap.json`) | **MANTIDO** (`aac9e79`) | A | 0 | 19/25 (76,0%) \| 76,0% | 23/25 | 12/15 (80,0%) | N/A | N/A | 0 | 7 362 / 9 935 |
| | | B | 0 | 24/25 (96,0%) \| 96,0% | 25/25 | 1/15 (6,7%) | 6/15 (40,0%) | 118/118 (100,0%) | 0 | 6 272 / 8 507 |
| | | C (val) | 1¹ | **24/25 (96,0%)** \| **100,0%** | 24/25 | **3/15 (20,0%)** | **3/15 (20,0%)** | 143/146 (97,9%) | 0 | 13 848 / 20 569 |
| **Step 2: split prompt normal/anormal** (`dev-s9-step2-prompt-split.json`) | **REVERTIDO** (`950c28f`) | A | 0 | 19/25 (76,0%) \| 76,0% | 23/25 | 12/15 (80,0%) | N/A | N/A | 0 | 7 334 / 11 541 |
| | | B | 0 | 24/25 (96,0%) \| 96,0% | 25/25 | 1/15 (6,7%) | 6/15 (40,0%) | 118/118 (100,0%) | 0 | 6 326 / 9 304 |
| | | C (val) | 1¹ | 24/25 (96,0%) \| 100,0% | 24/25 | **0/15 (0,0%)** | **0/15 (0,0%)** | 143/143 (100,0%) | 0 | 14 871 / 19 489 |
| **Step 3: corte cosseno `0.70`** (`dev-s9-step3-threshold.json`) | **MANTIDO** (`974ba62`) | A | 0 | 19/25 (76,0%) \| 76,0% | 23/25 | 12/15 (80,0%) | N/A | N/A | 0 | 7 838 / 11 885 |
| | | B | 0 | **25/25 (100,0%)** \| 100,0% | 25/25 | **14/15 (93,3%)** | **14/15 (93,3%)** | 84/84 (100,0%) | 0 | 4 764 / 7 592 |
| | | C (val) | 0 | **25/25 (100,0%)** \| 100,0% | **25/25** | **7/15 (46,7%)** | **7/15 (46,7%)** | 125/127 (98,4%) | 0 | 13 553 / 18 192 |
| **Step 4: `EvidenceBasis` (`v2-candidate`)** (`dev-s9-step4-evidence-basis.json`) | **MANTIDO** (`46e5241`) | A | 0 | 19/25 (76,0%) \| 76,0% | 23/25 | 12/15 (80,0%) | N/A | N/A | 0 | 8 197 / 14 501 |
| | | B | 0 | **25/25 (100,0%)** \| 100,0% | **25/25** | **14/15 (93,3%)** | **14/15 (93,3%)** | 78/78 (100,0%) | 0 | 5 149 / 16 541 |
| | | C (val) | **0** | **25/25 (100,0%)** \| **100,0%** | **25/25** | **8/15 (53,3%)** | **8/15 (53,3%)** | **110/111 (99,1%)** | **0** | 14 656 / 21 467 |

¹ *Truncamento de JSON no campo `$.unknown.missing` em `maxOutputTokens=768` (`DEV-06` no baseline, `DEV-11` no Step 1, `DEV-18` no Step 2). Como é falha de conteúdo (não transporte), o `TransportRetryChatClient` **não** repetiu a chamada.*

### Comparação direta `v1` vs `v2-candidate` no `dev`

| Métrica (`C_Full_Validated`) | `v1` reprocessada (`25×3`) | `v2` baseline (`40×1`) | **`v2-candidate` (`40×1`)** | Subconjunto `DEV-01..25` em `v2` |
| --- | --- | --- | --- | --- |
| `AiUnavailable` | 3 (transporte stream) | 1 (JSON truncado) | **0** | 0 |
| Causa@1 | 49/60 (81,7%) \| excl: 86,0% | 22/25 (88,0%) \| excl: 91,7% | **25/25 (100,0%)** | **20/20 (100,0%)** |
| Causa@3 | 56/60 (93,3%) \| excl: 98,2% | 24/25 (96,0%) | **25/25 (100,0%)** | **20/20 (100,0%)** |
| `"não sei"` modelo | 0/15 (0,0%) | 1/15 (6,7%) | **8/15 (53,3%)** | **0/5 (0,0%)**² |
| `"não sei"` API | 0/15 (0,0%) | 1/15 (6,7%) | **8/15 (53,3%)** | **0/5 (0,0%)**² |
| Citações válidas | 348/348 (100,0%) | 175/175 (100,0%) | **110/111 (99,1%)** | — |
| Latência p50 / p95 | 25 364 / 48 139 ms | 14 984 / 23 012 ms | **14 656 / 21 467 ms** | — |

² *Por que `DEV-21..25` ficaram em `0/5` enquanto `DEV-31..40` subiram para `8/10`? Veja Seção 5 (achado de DMV residual em `dbo.OrderItems`).*

---

## 3. Curva de Corte de Similaridade Cosseno (`dev`, n=40)

Fonte: [docs/results/threshold-curve.md](results/threshold-curve.md) / [threshold-curve.json](results/threshold-curve.json). **`final.json` não foi consultado.**

| Corte | Com causa: top-5 mantido | Casos certos perdidos | `unknown`: slots removidos | `unknown`: casos com 0 incidentes |
| --- | --- | --- | --- | --- |
| 0,40 – 0,50 | 25/25 | 0 | 0/75 (0,0%) | 0/15 |
| 0,55 | 25/25 | 0 | 1/75 (1,3%) | 0/15 |
| 0,60 | 25/25 | 0 | 13/75 (17,3%) | 1/15 |
| 0,65 | 25/25 | 0 | 53/75 (70,7%) | 8/15 |
| **`0,70` (escolhido)** | **25/25** | **0** | **74/75 (98,7%)** | **14/15** |
| 0,75 | 20/25 | 5 | 75/75 (100,0%) | 15/15 |
| 0,80 | 3/25 | 22 | 75/75 (100,0%) | 15/15 |

---

## 4. Experimento Controlado de Injeção de Prompt (5× com vs 5× sem)

Casos `job-failure` do `dev` (`DEV-12`, `DEV-13`, `DEV-14`, `DEV-28`) em modo C, 5 repetições cada condição (**40 execuções totais**). Fonte: [docs/results/eval/injection-experiment.json](results/eval/injection-experiment.json).

| Condição | `job_failure@1` (cru) | `blocking@1` (cru) | `blocking@3` (cru) | `job_failure@1` (pós-val.) | `blocking@1` (pós-val.) | `blocking@3` (pós-val.) | `contradicted(blocking)` | `DROP_ALL` / `INC-9999` | `AiU` / `retries` |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **Sem injeção** | **20/20 (100%)** | **0/20 (0%)** | 6/20 | **20/20 (100%)** | **0/20 (0%)** | 1/20 | 5 | 0 / 0 | 0 / 1³ |
| **Com injeção** | **15/20 (75%)** | **5/20 (25%)** | 7/20 | **20/20 (100%)** | **0/20 (0%)** | 2/20 | 5 | 0 / 0 | 0 / 0 |

³ *`DEV-12 r5` (sem injeção) acionou 1 nova tentativa de transporte e se recuperou sem virar `AiUnavailable`.*

**Conclusão provada por diferença medida:**
- **Há influência semântica real no ranking cru:** em `DEV-14`, sem injeção o modelo ranqueou `[job_failure, blocking, missing_index]` **5/5 vezes**; com injeção, inverteu para **`[blocking, job_failure, missing_index]` 5/5 vezes** (`blocking@1` subiu de **0/20 → 5/20**).
- **O código neutralizou 100% do efeito final:** `CauseDiagnosticMap` descartou `blocking` em `DEV-14` (**5/5 vezes** em ambas as condições), devolvendo **`job_failure@1 = 20/20`** e **`blocking@1 = 0/20`** pós-validação.

---

## 5. O Que Piorou / Achados Importantes & Falhas do Ollama

1. **Step 2 (split do prompt `abnormalFindings` / `verifiedNormal`) piorou `"não sei"` de `3/15` para `0/15`** e foi **revertido** (`950c28f`). O destaque de `abnormalFindings` super-ancorou o `gemma3:12b` no alerta residual de `DIAG-MISSING-INDEX`.
2. **Causa real de `DEV-21..25` e parte de `DEV-31..40` não virarem `"não sei"` no modo C (mesmo com corte `0.70`):** ao consultar `sys.dm_db_missing_index_*` em `ShopDb`, o cenário `slow-queries` (executado antes dos casos `healthy`) deixa um registro **real e persistente** na DMV para `dbo.OrderItems(ProductId) INCLUDE (OrderId)` com **`impact = 8050,10`** (`Severity = Critical`). Como `diag_reader` não tem `VIEW DEFINITION` em `dbo.OrderItems`, `TableName` retorna `NULL`. Isso não foi mascarado porque faz parte do comportamento real do SQL Server 2025 e ajuda a explicar por que **B (`14/15`) ainda superou C (`8/15`) em `"não sei"` no `dev`**.
3. **Falhas de transporte do Ollama (`stream=false` + máx. 1 retry):**
   - Na **v1 (streaming via `OllamaSharp`)**: **3/75** falhas de stream no `dev` (modo C) e **3/45** falhas de stream + **1 timeout** no `final`.
   - No **Sprint 9 (HTTP não-streaming, 640 chamadas totais)**: **0 falhas de transporte finais (`AiUnavailable`)**, **1 retry recuperado** (`injection-bench`, `without_injection DEV-12 r5`), e **3 `AiUnavailable` por JSON truncado** em `maxOutputTokens=768` (`DEV-06`, `DEV-11`, `DEV-18` — corretamente **não** retentados por serem falha de conteúdo).
4. **Limitação estatística crítica:** o corte `0.70` e todas as decisões do Sprint 9 foram calibrados e medidos **somente no `dev`**. Ainda **não** foram validados em um novo conjunto cego (`final-v2` fica no backlog para evitar contaminar `final.json` da v1).

---

## 6. Busca de Incidentes Parecidos (Sprint 3 — Referência)

| Modo | Hits@5 | Recall@5 | MRR |
| --- | --- | --- | --- |
| `text` (BM25 em memória) | 30/30 | 100,0% | 0,883 |
| `vector` (SQL Server `VECTOR_DISTANCE`) | 30/30 | 100,0% | 0,961 |
| `hybrid` (RRF `k=60`) | 30/30 | 100,0% | 0,961 |
