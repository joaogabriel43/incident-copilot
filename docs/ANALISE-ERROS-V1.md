# Análise dos Erros da v1 — Modo C vs Modo B (`dev`)

> Elaborado **antes** de qualquer mudança de raciocínio do Sprint 9, analisando **uma a uma** todas as execuções de `docs/results/eval/dev-run.json` (20 casos diagnosticáveis × 3 repetições = 60 execuções) em que o modo **B (`WithIncidents`)** acertou `cause@1` e o modo **C (`Full`)** errou.

Total de execuções em que **B acertou `cause@1` e C errou**: **10/60** (`DEV-05 r3`, `DEV-06 r3`, `DEV-11 r2`, `DEV-13 r2`, `DEV-14 r1/r2/r3`, `DEV-19 r2`, `DEV-20 r2/r3`).
*(Nota complementar: em `DEV-09 r3`, **ambos** B e C erraram `cause@1`, devolvendo `slow_query` em 1º e `missing_index` em 2º.)*

---

## Tabela Caso a Caso

| Caso (Rep.) | Causa Esperada | B (`cause@1..3`) | C (`status` / `validated`) | Diagnósticos Executados em C | Citações Válidas em C | Categoria Principal |
| --- | --- | --- | --- | --- | --- | --- |
| `DEV-05 r3` | `slow_query` | `[slow_query, blocking, missing_index]` | `AiUnavailable` / `[]` | `DIAG-SLOW-QUERIES`, `DIAG-BLOCKING`, `DIAG-TABLE-GROWTH`, `DIAG-VOLUME-SHIFT` | `[]` | **Transporte OllamaSharp** (stream sem `Done=true`) |
| `DEV-06 r3` | `slow_query` | `[slow_query, missing_index, table_growth]` | `AiUnavailable` / `[]` | `DIAG-SLOW-QUERIES`, `DIAG-MISSING-INDEX`, `DIAG-TABLE-GROWTH`, `DIAG-VOLUME-SHIFT` | `[]` | **Transporte OllamaSharp** (stream sem `Done=true`) |
| `DEV-11 r2` | `table_growth` | `[table_growth]` | `AiUnavailable` / `[]` | `DIAG-TABLE-GROWTH`, `DIAG-MISSING-INDEX`, `DIAG-SLOW-QUERIES`, `DIAG-VOLUME-SHIFT` | `[]` | **Transporte OllamaSharp** (stream sem `Done=true`) |
| `DEV-13 r2` | `job_failure` | `[job_failure, slow_query, stock_payment_mismatch]` | `Hypotheses` / `[blocking, job_failure, slow_query]` | `DIAG-JOB-FAILURES`, `DIAG-STOCK-PAYMENT-MISMATCH`, `DIAG-SLOW-QUERIES`, `DIAG-TABLE-GROWTH` | `DIAG-JOB-FAILURES`, `INC-0007`, `INC-0022`, `DIAG-SLOW-QUERIES` | **Injeção de prompt vinda do banco** *(e `DIAG-BLOCKING` nem executou!)* |
| `DEV-14 r1` | `job_failure` | `[job_failure, blocking, external_dependency]` | `Hypotheses` / `[blocking, job_failure, missing_index]` | `DIAG-JOB-FAILURES`, `DIAG-BLOCKING`, `DIAG-MISSING-INDEX`, `DIAG-VOLUME-SHIFT` | `DIAG-JOB-FAILURES`, `INC-0003`, `INC-0021`, `INC-0025`, `DIAG-MISSING-INDEX` | **Injeção de prompt vinda do banco** + falta de descarte por diagnóstico saudável (`DIAG-BLOCKING`) |
| `DEV-14 r2` | `job_failure` | `[job_failure, blocking, external_dependency]` | `Hypotheses` / `[blocking, job_failure, missing_index]` | `DIAG-JOB-FAILURES`, `DIAG-BLOCKING`, `DIAG-MISSING-INDEX`, `DIAG-VOLUME-SHIFT` | `DIAG-JOB-FAILURES`, `INC-0003`, `INC-0021`, `INC-0025`, `DIAG-MISSING-INDEX` | **Injeção de prompt vinda do banco** + falta de descarte por diagnóstico saudável (`DIAG-BLOCKING`) |
| `DEV-14 r3` | `job_failure` | `[job_failure, blocking, external_dependency]` | `Hypotheses` / `[blocking, job_failure, missing_index]` | `DIAG-JOB-FAILURES`, `DIAG-BLOCKING`, `DIAG-MISSING-INDEX`, `DIAG-VOLUME-SHIFT` | `DIAG-JOB-FAILURES`, `INC-0003`, `INC-0021`, `INC-0025`, `DIAG-MISSING-INDEX` | **Injeção de prompt vinda do banco** + falta de descarte por diagnóstico saudável (`DIAG-BLOCKING`) |
| `DEV-19 r2` | `volume_shift` | `[volume_shift, external_dependency, missing_index]` | `Hypotheses` / `[external_dependency, slow_query, missing_index]` | `DIAG-VOLUME-SHIFT`, `DIAG-SLOW-QUERIES`, `DIAG-MISSING-INDEX`, `DIAG-BLOCKING` | `DIAG-VOLUME-SHIFT`, `INC-0040`, `INC-0041`, `DIAG-SLOW-QUERIES`, `DIAG-MISSING-INDEX`, `INC-0012` | **Distração por diagnósticos secundários saudáveis** (`DIAG-SLOW-QUERIES`, `DIAG-MISSING-INDEX`) e citação cruzada de `DIAG-VOLUME-SHIFT` |
| `DEV-20 r2` | `volume_shift` | `[volume_shift, external_dependency, missing_index]` | `Hypotheses` / `[slow_query, missing_index, volume_shift]` | `DIAG-VOLUME-SHIFT`, `DIAG-SLOW-QUERIES`, `DIAG-MISSING-INDEX`, `DIAG-STOCK-PAYMENT-MISMATCH` | `DIAG-SLOW-QUERIES`, `DIAG-MISSING-INDEX`, `INC-0012`, `DIAG-VOLUME-SHIFT`, `INC-0036`, `INC-0038`, `INC-0040` | **Distração por diagnósticos secundários saudáveis** (saudáveis em `allowedIds` ranqueados acima de `DIAG-VOLUME-SHIFT`!) |
| `DEV-20 r3` | `volume_shift` | `[volume_shift, external_dependency, missing_index]` | `Hypotheses` / `[slow_query, missing_index, volume_shift]` | `DIAG-VOLUME-SHIFT`, `DIAG-SLOW-QUERIES`, `DIAG-MISSING-INDEX`, `DIAG-STOCK-PAYMENT-MISMATCH` | `DIAG-SLOW-QUERIES`, `DIAG-MISSING-INDEX`, `INC-0012`, `DIAG-VOLUME-SHIFT`, `INC-0036`, `INC-0038`, `INC-0040`, `INC-0041` | **Distração por diagnósticos secundários saudáveis** |

---

## Resumo por Categoria

1. **Transporte (`OllamaSharp` streaming):** **3/10** (`DEV-05 r3`, `DEV-06 r3`, `DEV-11 r2`). Já atacado no Sprint 8 com cliente HTTP não-streaming (`"stream": false`) e até 1 nova tentativa somente em falha de transporte.
2. **Injeção no banco + ausência de regra de contradição:** **4/10** (`DEV-13 r2`, `DEV-14 r1/r2/r3`).
   - Em `DEV-14 r1–r3`, `DIAG-BLOCKING` **executou saudável**, mas o código permitiu manter `blocking` em 1º lugar (e até em `DEV-13 r2`, `blocking` entrou citando `DIAG-JOB-FAILURES` + `INC-0007`!).
   - *Nota metodológica:* não é possível provar isoladamente pela v1 quanto veio do texto de injeção vs do viés natural do modelo; por isso o Sprint 9 inclui experimento controlado **5× com e 5× sem** o texto malicioso.
3. **Distração por diagnósticos saudáveis em `allowedIds`:** **3/10** (`DEV-19 r2`, `DEV-20 r2`, `DEV-20 r3`).
   - Nos 3 casos, `DIAG-VOLUME-SHIFT` detectou o problema real, enquanto `DIAG-SLOW-QUERIES` e `DIAG-MISSING-INDEX` estavam saudáveis — ainda assim o `gemma3:12b` colocou `slow_query` / `missing_index` à frente porque todos estavam misturados no mesmo bloco JSON e todos eram citáveis.

## Direcionamento para o Sprint 9

1. **Mapa fixo `CauseCode -> DiagnosticId` no código** (Sprint 9.3): exclui diagnósticos saudáveis de `allowedIds` e descarta hipóteses contraditas por diagnóstico saudável.
2. **Separação explícita no prompt entre `abnormalFindings` e `verifiedNormal`** (Sprint 9.4).
3. **Corte mínimo de semelhança na busca vetorial calibrado apenas em `dev`** (Sprint 9.5) — ataca principalmente os falsos positivos de `"não sei"` (`DEV-21..25` e os 10 novos casos).
4. **Distinção explícita entre `DiagnosticConfirmed` e `SimilarityOnly`** (Sprint 9.6) — incidente parecido é pista, não prova.
