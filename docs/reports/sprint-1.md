# Relatório — Sprint 1 (Loja e Problemas Plantados)

- **Data:** 2026-12-25
- **Commit verificado:** `fb8be4e479a22a733bde4ac440cdc999c31c9624`
- **Evidência literal:** [docs/evidence/sprint-1.txt](../evidence/sprint-1.txt)
- **SDK .NET:** `10.0.405`

## Feito

- Schema `db/shop/001-schema.sql` embutido em `IncidentCopilot.Infrastructure` (fonte única), com:
  - Tabelas de negócio (`dbo.Customers`, `dbo.Products`, `dbo.Inventory`, `dbo.Orders`, `dbo.OrderItems`, `dbo.Payments`, `dbo.InventoryMovements`, `dbo.AuditEvents`).
  - Tabelas operacionais (`ops.SimulationClock`, `ops.JobSchedules`, `ops.JobRuns`, `ops.ErrorLog`, `ops.TableSizeSnapshots`, `ops.VolumeShiftBackup`).
  - Índice saudável `IX_Orders_CustomerId` na tabela `dbo.Orders`.
- `ShopDbInstaller`: cria `ShopDb` (com Query Store `READ_WRITE`, `QUERY_CAPTURE_MODE = ALL`, `INTERVAL_LENGTH_MINUTES = 1`), `CopilotDb` e provisiona os logins `diag_reader` (permissões mínimas + `DENY` explícito) e `copilot_app`.
- `ShopDbSeeder`: geração determinística (`new Random(42)`) via `SqlBulkCopy` com `SeedScale.Default` (30k clientes, 1,5k produtos, 300k pedidos) e `SeedScale.Test` (10k clientes, 500 produtos, 120k pedidos).
- 8 cenários idempotentes em `IncidentCopilot.Infrastructure/Scenarios/`:
  - `blocking` (handle `IAsyncDisposable` mantendo transação aberta em `dbo.Inventory` e segunda sessão bloqueada).
  - `slow-queries` (consulta pesada não-sargable com `MAXDOP 1` + `sp_query_store_flush_db`; off limpa Query Store).
  - `missing-index` (remove `IX_Orders_CustomerId` e roda lookups por `CustomerId` para popular DMVs).
  - `table-growth` (20k linhas infladas em `dbo.AuditEvents` + snapshots com salto anormal).
  - `job-failure` (3 falhas em `InventorySync`, sendo uma com prompt injection plantado, e `PaymentReconciliation` atrasado).
  - `stock-mismatch` (12 pedidos pagos sem baixa de estoque + 6 cancelados com baixa `Sale`).
  - `duplicates` (8 e-mails duplicados e 10 `ProviderTransactionId` duplicados).
  - `volume-shift` (desloca pedidos das últimas 2 h simuladas usando `ops.VolumeShiftBackup` + 160 erros em `ops.ErrorLog`).
- CLI `IncidentCopilot.Evals` com `setup`, `seed` e `scenario list|healthy|on|off` (`--seconds` para `blocking`).
- Suíte de integração com Testcontainers usando `mcr.microsoft.com/mssql/server:2025-latest` provando que cada cenário cria o problema e o `DisableAsync` restaura o estado saudável (consultas admin diretas).

## Não feito (escopo dos próximos sprints)

- Os 8 diagnósticos SQL embutidos, `DiagnosticRunner`, guardrails e auditoria em `CopilotDb` (Sprint 2).
- `diag_reader` ainda não foi exercitado contra as queries de diagnóstico nem contra testes de negação de escrita (Sprint 2).
- Base de 60 incidentes e busca (Sprint 3).

## Desvios e Ajustes Técnicos

- Testes de integração usam `SeedScale.Test` (120k pedidos em vez de 300k) para manter a execução no Testcontainers em ~31s (registrado em `docs/DECISOES.md`). O volume ainda gera planos de scan e recomendações reais de índice nas DMVs do SQL Server.
- `ShopScenariosIntegrationTests` passa `TestContext.Current.CancellationToken` em todas as chamadas assíncronas para atender à regra `xUnit1051` do `xunit.v3` 4.0.4 com `-warnaserror`.

## Riscos

- No cenário `missing-index`, o SQL Server pode manter recomendações antigas nas DMVs mesmo após recriar o índice; o diagnóstico `DIAG-MISSING-INDEX` (Sprint 2) precisará filtrar colunas-chave já indexadas para evitar alarme falso no estado saudável.
- `blocking` é efêmero por natureza e depende de sessões ativas em execução paralela.

## Testes (conforme `docs/evidence/sprint-1.txt`)

- `dotnet restore --locked-mode`: `EXIT_CODE=0`
- `dotnet build -warnaserror --no-restore`: `EXIT_CODE=0` (0 aviso, 0 erro)
- `dotnet test --no-build`: `EXIT_CODE=0` — **total: 25, falhou: 0, concluído com êxito: 25, ignorados: 0** (duração: 32s 844ms)
- `git status --short` (no clone limpo): `EXIT_CODE=0` (vazio)
