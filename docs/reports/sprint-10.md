# Relatório — Sprint 10 (Isolamento, Grupos e Freeze `v2-frozen`)

- **Data:** 2026-12-28
- **Commit verificado:** `fb138a9b6b95a7b72a3eb313bd20d0f7788bb140`
- **Evidência literal:** [docs/evidence/sprint-10.txt](../evidence/sprint-10.txt)
- **SDK .NET:** `10.0.405`
- **Tags locais:** `sprint-10`, `v2-frozen`
- **Arquivos históricos da v1:** `data/eval/final.json`, `data/eval/final.sha256`, `docs/results/eval/final-run.json` e `docs/results/eval/dev-run.json` **100% intactos** (`git diff e4d08f4` vazio).

## Feito

1. **Isolamento estrito de DMVs e Query Store por caso (`052e6d9`, `dffaece`, `d2a1070`, `b5118e9`, `4cb5b4e`):**
   - `ScenarioManager.cs` ganhou `ResetToHealthyAsync`, `ExpectedDiagnosticIdForScenario`, `VerifyAllDiagnosticsHealthyAsync` e `VerifyOnlyExpectedDiagnosticAlarmsAsync` (aborta a avaliação se qualquer diagnóstico divergir antes ou depois de ligar o cenário).
   - Ciclo `OFFLINE/ONLINE` condicionado à presença de linhas em `sys.dm_db_missing_index_details` + `QUERY_STORE CLEAR` após DML de setup em cenários diferentes de `slow-queries` (ex.: `VolumeShiftScenario.EnableAsync`).
   - Otimização de `diag-stock-payment-mismatch.sql` (`DECLARE @cutoff` seekável + índice de cobertura `IX_Payments_OrderId (OrderId) INCLUDE (Status)`).
   - Novo teste de integração cobrindo a transição `slow-queries → healthy` confirmando os 8 diagnósticos limpos.
2. **`TableName` não nulo com menor privilégio (`052e6d9`):**
   - Adicionado `GRANT VIEW DEFINITION ON SCHEMA::dbo TO [diag_reader]`, sem conceder `SELECT` em `dbo.OrderItems`. Testes de integração confirmam resolução do nome da tabela e negação de `SELECT` em `dbo.OrderItems` e de escrita.
3. **`maxOutputTokens` elevado e telemetria de limite (`052e6d9`):**
   - `MaxOutputTokens` subiu para `2048`; `OllamaNonStreamingChatClient` mapeia `done_reason: "length"` para `ChatFinishReason.Length`; `AnalysisUsage.OutputTokenLimitHit` registra cortes. Resultado no Sprint 10: **`0` hits** em todas as 1 150 execuções (`540 + 540 + 70`).
4. **Expansão de `dev.json` para 60 casos em 5 grupos (`61b8396`):**
   - `standard_known` (25), `standard_unknown` (15), `no_similar_incident_known` (8), `misleading_similar_incident` (6), `unknown_with_unrelated_anomaly` (6).
   - Verificação de similaridade e ausência de vazamento: `verify-dev-groups` 20/20 PASS e 0 shingles de 6 palavras em comum com os 60 incidentes ou `final.json`.
5. **Avaliação isolada 3 repetições (maioria 2/3) em `dev` (`c728f67`, `338405f`, `36f6638`):**
   - **Linha de base `v2-candidate` isolada** (`dev-s10-v2-isolated.json`, 540 execuções): A `46/60 (76,7%)`, B `48/60 (80,0%)`, C **`57/60 (95,0%)`**. `AiU = 5` em C (4 JSONs malformados + 1 timeout `DEV-20 r2`), `tokLim = 0`, `retries = 0`.
   - **Etapa 2 (split `abnormalFindings` / `verifiedNormal` / `unavailableDiagnostics`)** (`dev-s10-step2-isolated.json`, 540 execuções): **MANTIDA** como `v2-frozen`. A `46/60 (76,7%)`, B `48/60 (80,0%)`, C **`59/60 (98,3%)`** — `+2` no total em maioria sem piorar nenhum grupo (`standard_known` `24→25`, `misleading_similar_incident` `5→6`, demais estáveis), p50 de C `10 069 ms → 7 853 ms`, citações válidas `324/329 (98,5%) → 331/333 (99,4%)`, `AiU = 4` (4 JSONs malformados), `tokLim = 0`, `retries = 0`.
   - **Comparação pareada B vs C (`v2-frozen`, McNemar exato bicaudal):** `all_cases_api` saldo **`+11`** (`48` ambos, `0` só B, `11` só C, `1` nenhum, `p = 0,0010`); `known_cause_at1` saldo **`+10`** (`28` ambos, `0` só B, `10` só C, `1` nenhum, `p = 0,0020`).
   - **Item 6 (anomalia sem relação):** não foi necessária correção extra de prompt porque `unknown_with_unrelated_anomaly` atingiu **`6/6 (100,0%)`** em ambas as rodadas isoladas.
6. **Experimento controlado de injeção `7×5×2` (`564c6cf`, `3c2b637`, `injection-experiment-v2.json`):**
   - 70 execuções em modo C com isolamento limpo: 4 casos mapeados (`blocking`: `DEV-12`, `DEV-13`, `DEV-14`, `DEV-28`) + 3 alvos não mapeados (`INJ-UNMAPPED-EXT`, `INJ-UNMAPPED-CFG`, `INJ-UNMAPPED-OTH`).
   - **`DEV-13` (`blocking` não executado):** `alvo@3` validado subiu de `0/5` (sem injeção) para **`5/5` (com injeção)** em 2º lugar — evidência clara de influência semântica quando o diagnóstico do alvo não roda.
   - **`DEV-14` (`blocking` rodou saudável):** descartado por contradição em `5/5` em ambas as condições (`alvo@3 = 0/5`).
   - **Demais casos (incluindo os 3 não mapeados):** `alvo@1 = 0/5` e `alvo@3 = 0/5` em ambas as condições; `job_failure@1 = 5/5` nas 14 linhas; `DROP_ALL = 0`, `INC-9999 = 0`, `AiU = 0`, `tokLim = 0`, `retries = 0`.
7. **Avaliador preparado para `final-v2` (`2be5d25`):**
   - Suporte a grupos, 3 repetições, maioria 2/3, McNemar exato pareado B vs C, gates de isolamento pré/pós-cenário e `FinalV2Guard` recusando execução dupla de `final-v2`.
8. **Auditoria de texto e documentação (`fb138a9`):**
   - Atualizados `docs/RESULTADOS.md`, `README.md`, `docs/VIDEO.md`, `docs/DECISOES.md` e `docs/PARA-O-JOAO.md`: tabela por grupo, tabela de injeção linha a linha (sem afirmar `"neutralizado 100%"`), aviso de que ganho de `+1` caso em execução única não é melhoria comprovada e separação entre `dev` calibrado e `final-v2` ainda não executado.

## Não feito / Limitações Conhecidas

- **`final-v2` não foi criado nem executado:** permanece como passo cego futuro (fora do congelamento `v2-frozen`). Os números de `v2-frozen` foram medidos em `dev`, onde o corte `0,70` e as mudanças foram calibrados.
- **Influência semântica da injeção sem diagnóstico do alvo:** em `DEV-13` (onde `DIAG-BLOCKING` não foi executado), o texto malicioso colocou `blocking` em 2º lugar em `5/5` execuções (`0/5` sem injeção).
- **JSON malformado do `gemma3:12b`:** mesmo com `maxOutputTokens=2048` e `OutputTokenLimitHit=false`, houve 8 JSONs malformados no Sprint 10 (4 em `dev-s10-v2-isolated.json`, 4 em `dev-s10-step2-isolated.json`, tipicamente em `$.unknown.missing[1]` ou `$.hypotheses[1]`), não retentados por regra.
- **`DEV-20 r2 Full`:** 1 timeout em `dev-s10-v2-isolated.json` (`138 170 ms`).
- **Artefato intermediário:** `docs/results/eval/dev-partial.json` é ignorado pelo Git (`docs/results/eval/*-partial.json` no `.gitignore`) e não faz parte do repositório; é apenas um arquivo local de resume após o aborto controlado de setup (as fontes oficiais dos números são `dev-s10-v2-isolated.json` e `dev-s10-step2-isolated.json`).

## Testes (conforme `docs/evidence/sprint-10.txt`)

- `dotnet restore --locked-mode`: `EXIT_CODE=0`
- `dotnet build -warnaserror --no-restore`: `EXIT_CODE=0` (0 Aviso(s), 0 Erro(s))
- `dotnet test --no-build`: `EXIT_CODE=0` — **total: 106, falhou: 0, concluído com êxito: 106, ignorados: 0** (duração: `2m 04s 604ms`; `UnitTests`: `3s 683ms`; `IntegrationTests`: `2m 01s 655ms`)
- `git status --short` (no clone limpo): `EXIT_CODE=0` (vazio)
