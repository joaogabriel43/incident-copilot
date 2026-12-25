# Relatório — Sprint 2 (Diagnósticos)

- **Data:** 2026-12-25
- **Commit verificado:** `a81e0ad0b607cee421468e485d0c9823efcda1cf`
- **Evidência literal:** [docs/evidence/sprint-2.txt](../evidence/sprint-2.txt)
- **SDK .NET:** `10.0.405`

## Feito

- Catálogo fechado com os **8 diagnósticos** em `IncidentCopilot.Core/Diagnostics/` (SQL embutido somente leitura + interpretadores em C#):
  1. `DIAG-BLOCKING`
  2. `DIAG-SLOW-QUERIES`
  3. `DIAG-MISSING-INDEX`
  4. `DIAG-TABLE-GROWTH`
  5. `DIAG-JOB-FAILURES`
  6. `DIAG-STOCK-PAYMENT-MISMATCH`
  7. `DIAG-DUPLICATES`
  8. `DIAG-VOLUME-SHIFT`
- `DiagnosticParameters.Validate`: validação tipada de parâmetros com defaults, intervalos, limites de tamanho, rejeição de chaves desconhecidas e suporte a `JsonElement`.
- `CopilotDbContext` (EF Core 10) com tabela de auditoria `DiagnosticRuns`.
- `DiagnosticRunner` executando sob o login restrito `diag_reader` com:
  - `SET LOCK_TIMEOUT 2000; SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;`
  - Timeout padrão 5 s (máximo 15 s).
  - Limite de 200 linhas (solicita `@maxRows = 201` para detectar truncamento real e marcar `Status = RowLimit`).
  - Limite de 1 KB por célula string.
  - Somente `SqlParameter`.
  - Auditoria gravada *antes* da execução e atualizada *depois* em `CopilotDb`.
- Endpoint mínimo `GET /api/diagnostics` exposto em `IncidentCopilot.Api` (análises e demais endpoints ficam para o Sprint 6).
- Testes unitários (`DiagnosticUnitTests`): catálogo único de 8 itens, scan estático anti-DML/DDL e presença de `@maxRows` em todos os `.sql`, validação de parâmetros e interpretadores (incluindo ruído de baixo impacto).
- Testes de integração (`DiagnosticsIntegrationTests`, Testcontainers SQL Server 2025):
  - Todos os 8 diagnósticos detectam seu cenário e retornam `Severity.None` no estado saudável com auditoria gravada.
  - `diag_reader` tem `INSERT`, `UPDATE`, `DELETE`, `CREATE TABLE`, `EXEC` e `SELECT` em tabela não concedida (`dbo.AuditEvents`) negados.
  - Timeout de comando (`WAITFOR DELAY`), lock timeout (erro 1222), limite de 200 linhas e limite de 1 KB por célula testados e auditados.

## Não feito (escopo dos próximos sprints)

- Endpoint `POST /api/diagnostics/{id}/runs` não foi exposto diretamente (execução de diagnósticos via API acontecerá dentro de `POST /api/analyses` no Sprint 6).
- Base de 60 incidentes e busca texto/vetor/híbrida (Sprint 3).
- Pipeline de IA, validação de citações e testes de prompt injection (Sprint 4).

## Desvios e Correções Reais Encontradas pelo `verify.ps1`

- Em `diag-missing-index.sql`, `LIKE '[' + c.name + ']%'` tratava `[...]` como classe de caracteres wildcard no T-SQL (bug real!). Corrigido para `CHARINDEX('[' + c.name + ']', mid.equality_columns) = 1` (`01767ec`).
- `ScenarioManager.ResetToHealthyAsync` passou a limpar o Query Store **por último** (`08cd872`), evitando que DDL/DML de limpeza de outros cenários permanecesse como query lenta.
- `MissingIndexDiagnostic.Interpret` passou a ignorar dicas de baixo impacto (`ImpactScore < 500`), evitando alarme falso causado por 1 seek isolado (`dbo.Payments([Status])`, score `70.4`) durante a verificação em clone limpo (`a81e0ad`).
- Em `ShopDbSeeder`, os snapshots de tamanho agora terminam em `now - 1h` para que os snapshots de pico do cenário `table-growth` sejam sempre os mais recentes (`b9764ed`).

## Riscos

- `VIEW SERVER PERFORMANCE STATE` continua sendo necessário para `DIAG-BLOCKING` e `DIAG-MISSING-INDEX` (documentado no ADR-0001).
- Em um servidor compartilhado real, recomendações de índice de baixo impacto podem variar conforme a carga; o limiar `500` foi escolhido empiricamente neste sandbox.

## Testes (conforme `docs/evidence/sprint-2.txt`)

- `dotnet restore --locked-mode`: `EXIT_CODE=0`
- `dotnet build -warnaserror --no-restore`: `EXIT_CODE=0` (0 aviso, 0 erro)
- `dotnet test --no-build`: `EXIT_CODE=0` — **total: 49, falhou: 0, concluído com êxito: 49, ignorados: 0** (duração: 1m 04s 768ms)
- `git status --short` (no clone limpo): `EXIT_CODE=0` (vazio)
