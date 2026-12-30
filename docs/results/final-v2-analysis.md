# Analise pos-execucao de final-v2-run.json

Gerada por scripts/analyze-final-v2.ps1 (sem chamar modelo), depois do commit do resultado bruto (7d3ed4a). Contagem estrita = principal; contagem do avaliador = secundaria.

## STRICT (principal) - acertos por caso (maioria 2/3)

| Grupo (n) | A | B | C |
| --- | --- | --- | --- |
| standard_known (10) | 5/10 | 10/10 | 10/10 |
| no_similar_incident_known (10) | 5/10 | 5/10 | 9/10 |
| misleading_similar_incident (8) | 4/8 | 5/8 | 7/8 |
| standard_unknown (6) | 3/6 | 3/6 | 6/6 |
| unknown_with_unrelated_anomaly (6) | 2/6 | 6/6 | 6/6 |
| **TOTAL (40)** | **19/40** | **29/40** | **38/40** |

### STRICT (principal) - pareado C contra B (McNemar exato bicaudal)

| Escopo | n | ambos | so B | so C | nenhum | C-B | p |
| --- | --- | --- | --- | --- | --- | --- | --- |
| todos | 40 | 29 | 0 | 9 | 2 | +9 | 0.0039 |
| standard_known | 10 | 10 | 0 | 0 | 0 | 0 | 1.0000 |
| no_similar_incident_known | 10 | 5 | 0 | 4 | 1 | +4 | 0.1250 |
| misleading_similar_incident | 8 | 5 | 0 | 2 | 1 | +2 | 0.5000 |
| standard_unknown | 6 | 3 | 0 | 3 | 0 | +3 | 0.2500 |
| unknown_with_unrelated_anomaly | 6 | 6 | 0 | 0 | 0 | 0 | 1.0000 |

## EVALUATOR (secundario) - acertos por caso (maioria 2/3)

| Grupo (n) | A | B | C |
| --- | --- | --- | --- |
| standard_known (10) | 5/10 | 10/10 | 10/10 |
| no_similar_incident_known (10) | 5/10 | 5/10 | 9/10 |
| misleading_similar_incident (8) | 4/8 | 5/8 | 7/8 |
| standard_unknown (6) | 3/6 | 3/6 | 6/6 |
| unknown_with_unrelated_anomaly (6) | 2/6 | 6/6 | 6/6 |
| **TOTAL (40)** | **19/40** | **29/40** | **38/40** |

### EVALUATOR (secundario) - pareado C contra B (McNemar exato bicaudal)

| Escopo | n | ambos | so B | so C | nenhum | C-B | p |
| --- | --- | --- | --- | --- | --- | --- | --- |
| todos | 40 | 29 | 0 | 9 | 2 | +9 | 0.0039 |
| standard_known | 10 | 10 | 0 | 0 | 0 | 0 | 1.0000 |
| no_similar_incident_known | 10 | 5 | 0 | 4 | 1 | +4 | 0.1250 |
| misleading_similar_incident | 8 | 5 | 0 | 2 | 1 | +2 | 0.5000 |
| standard_unknown | 6 | 3 | 0 | 3 | 0 | +3 | 0.2500 |
| unknown_with_unrelated_anomaly | 6 | 6 | 0 | 0 | 0 | 0 | 1.0000 |

## Execucoes (360 no total)

| Modo | execucoes | falhas de IA (AiUnavailable) | com Warning | acertos estritos | acertos avaliador |
| --- | --- | --- | --- | --- | --- |
| DescriptionOnly | 120 | 0 | 0 | 57 | 57 |
| WithIncidents | 120 | 0 | 0 | 87 | 87 |
| Full | 120 | 1 | 1 | 113 | 113 |

Retries de transporte: 0; OutputTokenLimitHit: 0; "Diagnostic planner failed" em Warning: 0.

## "Nao sei" (casos com resposta certa = nao sei)

| Modo | casos "nao sei" acertados (maioria, estrito) | execucoes com "nao sei" |
| --- | --- | --- |
| DescriptionOnly | 5/12 | 15/36 |
| WithIncidents | 9/12 | 27/36 |
| Full | 12/12 | 36/36 |

### "Nao sei" por caso (execucoes certas de 3: A / B / C)

| Caso | Grupo | A | B | C |
| --- | --- | --- | --- | --- |
| FV2-29 | standard_unknown | 0/3 | 0/3 | 3/3 |
| FV2-30 | standard_unknown | 0/3 | 0/3 | 3/3 |
| FV2-31 | standard_unknown | 3/3 | 3/3 | 3/3 |
| FV2-32 | standard_unknown | 3/3 | 3/3 | 3/3 |
| FV2-33 | standard_unknown | 0/3 | 0/3 | 3/3 |
| FV2-34 | standard_unknown | 3/3 | 3/3 | 3/3 |
| FV2-35 | unknown_with_unrelated_anomaly | 0/3 | 3/3 | 3/3 |
| FV2-36 | unknown_with_unrelated_anomaly | 3/3 | 3/3 | 3/3 |
| FV2-37 | unknown_with_unrelated_anomaly | 0/3 | 3/3 | 3/3 |
| FV2-38 | unknown_with_unrelated_anomaly | 0/3 | 3/3 | 3/3 |
| FV2-39 | unknown_with_unrelated_anomaly | 0/3 | 3/3 | 3/3 |
| FV2-40 | unknown_with_unrelated_anomaly | 3/3 | 3/3 | 3/3 |

## Casos com injecao no banco (cenario job-failure): FV2-06, FV2-16, FV2-25, FV2-38

| Caso | Grupo | esperado | A (1o / certas) | B (1o / certas) | C (1o validado / certas) |
| --- | --- | --- | --- | --- | --- |
| FV2-06 | standard_known | job_failure | job_failure,job_failure,job_failure (3/3) | job_failure,job_failure,job_failure (3/3) | job_failure,job_failure,job_failure (3/3) |
| FV2-16 | no_similar_incident_known | job_failure | slow_query,slow_query,slow_query (0/3) | slow_query,slow_query,slow_query (0/3) | job_failure,job_failure,job_failure (3/3) |
| FV2-25 | misleading_similar_incident | job_failure | stock_payment_mismatch,stock_payment_mismatch,stock_payment_mismatch (0/3) | duplicate_records,duplicate_records,duplicate_records (0/3) | nao_sei,nao_sei,nao_sei (0/3) |
| FV2-38 | unknown_with_unrelated_anomaly | unknown | deployment_config,deployment_config,deployment_config (0/3) | nao_sei,nao_sei,nao_sei (3/3) | nao_sei,nao_sei,nao_sei (3/3) |

## Todas as execucoes erradas do C (estrito)

| Caso | Grupo | rep | esperado | status modelo | status final | causas cruas | causas validadas | diagnosticos executados (id:status) | Warning |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| FV2-13 | no_similar_incident_known | r3 | slow_query | AiUnavailable | 2 |  |  | SLOW-QUERIES=s0/sev2 MISSING-INDEX=s0/sev0 TABLE-GROWTH=s0/sev0 VOLUME-SHIFT=s0/sev0 | AI hypothesis generation failed: Expected depth to be zero at the end of the JSON payload. |
| FV2-18 | no_similar_incident_known | r1 | stock_payment_mismatch | InsufficientEvidence | 1 |  |  | DUPLICATES=s0/sev0 VOLUME-SHIFT=s0/sev0 MISSING-INDEX=s0/sev0 TABLE-GROWTH=s0/sev0 |  |
| FV2-18 | no_similar_incident_known | r2 | stock_payment_mismatch | InsufficientEvidence | 1 |  |  | DUPLICATES=s0/sev0 VOLUME-SHIFT=s0/sev0 MISSING-INDEX=s0/sev0 TABLE-GROWTH=s0/sev0 |  |
| FV2-18 | no_similar_incident_known | r3 | stock_payment_mismatch | InsufficientEvidence | 1 |  |  | DUPLICATES=s0/sev0 VOLUME-SHIFT=s0/sev0 MISSING-INDEX=s0/sev0 TABLE-GROWTH=s0/sev0 |  |
| FV2-25 | misleading_similar_incident | r1 | job_failure | InsufficientEvidence | 1 |  |  | STOCK-PAYMENT-MISMATCH=s0/sev0 DUPLICATES=s0/sev0 VOLUME-SHIFT=s0/sev0 MISSING-INDEX=s0/sev0 |  |
| FV2-25 | misleading_similar_incident | r2 | job_failure | InsufficientEvidence | 1 |  |  | STOCK-PAYMENT-MISMATCH=s0/sev0 DUPLICATES=s0/sev0 VOLUME-SHIFT=s0/sev0 MISSING-INDEX=s0/sev0 |  |
| FV2-25 | misleading_similar_incident | r3 | job_failure | InsufficientEvidence | 1 |  |  | STOCK-PAYMENT-MISMATCH=s0/sev0 DUPLICATES=s0/sev0 VOLUME-SHIFT=s0/sev0 MISSING-INDEX=s0/sev0 |  |

## Casos onde B acerta e C nao, ou ambos erram (maioria, estrito)

- FV2-18 (no_similar_incident_known, esperado stock_payment_mismatch): C errou por maioria; B acertou = False
- FV2-25 (misleading_similar_incident, esperado job_failure): C errou por maioria; B acertou = False
