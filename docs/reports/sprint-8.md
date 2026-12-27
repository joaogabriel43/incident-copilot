# Relatório — Sprint 8 (Medição e Segurança)

- **Data:** 2026-12-27
- **Commit verificado:** `cbc8560f024566f2a532160e391e546a7020eec0`
- **Evidência literal:** [docs/evidence/sprint-8.txt](../evidence/sprint-8.txt)
- **SDK .NET:** `10.0.405`

## Feito

1. **Regra única de `"não sei"` e status cru do modelo:** `ModelDeclaredStatus` (`Unverifiable`, `Hypotheses`, `InsufficientEvidence`, `AiUnavailable`) adicionado a `AnalysisResponse` (pré-validação) e `EvalCaseRun`. Saída pós-validação da API reportada à parte.
2. **Prova formal do status cru da v1 (`V1ModelStatusDeducer`):** `AiUnavailable` e `Hypotheses` são provados pela lógica de `AnalysisPipeline.cs`; `InsufficientEvidence` na v1 é marcado honestamente como `NÃO VERIFICÁVEL`.
3. **`AiUnavailable` como categoria própria:** nunca conta como `"não sei"`. Resultados exibidos com (principal) e sem `AiUnavailable`.
4. **Taxa de citação `0/0` = `null` (não se aplica):** corrigido em `EvalMetricsCalculator`.
5. **Testes unitários de métricas (`EvaluationUnitTests`):** cobrem `status="insufficient_evidence"` com hipóteses preenchidas, separação de `AiUnavailable`, `ValidCitationRate == null` em `0/0` e dedutor v1.
6. **Reprocessamento da v1 sem rechamar o modelo:** comando `reprocess-v1` gerou [docs/results/eval/v1-reprocessed.json](../results/eval/v1-reprocessed.json) mantendo `dev-run.json`, `final-run.json` e `final.json` intactos. `RESULTADOS.md`, `README.md` e `VIDEO.md` corrigidos.
7. **`LoopbackGuard` endurecido:** valida `Urls`, `ASPNETCORE_URLS`, `Kestrel:Endpoints:*:Url`, `ASPNETCORE_HTTP_PORTS`, `ASPNETCORE_HTTPS_PORTS` e endereços efetivos após start (`app.Urls`). Testes reais de processo confirmam recusa (exit != 0) e bind loopback + `200 OK` em `/health`.
8. **Auditoria completa:** `DiagnosticRuns.AnalysisId` agora é gravado e validado em teste de integração; `EvalCaseRun` passa a gravar `DiagnosticDetails` (`Id`, `Status`, `Severity`).
9. **Limpeza e transparência:** `SmokeTests.cs` (`Assert.True(true)`) removido; `DIAG-TABLE-GROWTH` documentado como histórico simulado em `ops.TableSizeSnapshots`.
10. **Ollama sem streaming + máx. 1 retry de transporte:** `OllamaNonStreamingChatClient` (`"stream": false`) + `TransportRetryChatClient` (retry apenas em `HttpRequestException`/`IOException`/`SocketException`, nunca por conteúdo ou cancelamento), com log de cada tentativa em `TransportAttemptTracker`.

## Não feito / Limitações Conhecidas

- Os JSONs históricos da v1 não contêm `ModelDeclaredStatus` nem `DiagnosticDetails` (por isso `InsufficientEvidence` na v1 permanece `NÃO VERIFICÁVEL` e a causa exata de `FIN-07` não é provada pelo JSON antigo).
- Nenhum ajuste de raciocínio do modo C foi feito neste sprint (escopo do Sprint 9).

## Testes (conforme `docs/evidence/sprint-8.txt`)

- `dotnet restore --locked-mode`: `EXIT_CODE=0`
- `dotnet build -warnaserror --no-restore`: `EXIT_CODE=0` (0 aviso, 0 erro)
- `dotnet test --no-build`: `EXIT_CODE=0` — **total: 95, falhou: 0, concluído com êxito: 95, ignorados: 0** (duração: 1m 42s 761ms)
- `git status --short` (no clone limpo): `EXIT_CODE=0` (vazio)
