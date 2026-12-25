# Registro de Decisões

Decisões tomadas autonomamente para destravar o desenvolvimento sem violar as decisões fechadas.

| # | Sprint | Decisão | Motivo / Alternativa Rejeitada |
| --- | --- | --- | --- |
| D1 | 0 | Instalar o SDK .NET 10 localmente em `.\.dotnet\` (gitignored) via `dotnet-install.ps1` e fixar no `global.json` com `rollForward: latestPatch`. | Mantém tudo dentro desta pasta sem alterar a máquina do João (que tinha apenas SDK 9.0.203). |
| D2 | 0 | Usar 6 projetos: `Core`, `Infrastructure`, `Api`, `Evals`, `UnitTests`, `IntegrationTests` e solução `IncidentCopilot.slnx` (ou `.sln` se houver incompatibilidade). | Monólito simples conforme decisão fechada 2, sem MediatR, CQRS ou filas. |
| D3 | 0 | Imagem SQL Server: `mcr.microsoft.com/mssql/server:2025-latest` em `compose.yaml` e Testcontainers, porta `127.0.0.1:14333`, `MSSQL_MEMORY_LIMIT_MB=3072`. | Garante suporte nativo ao tipo `VECTOR` (GA) e mantém uso de memória compatível com o Docker de 8 GB. |
| D4 | 0 | Usar relógio simulado em `ShopDb.ops.SimulationClock` (`2026-11-30T12:00:00Z`) para dados e diagnósticos de negócio. | Garante determinismo entre execuções e testes. Em produção seria `SYSUTCDATETIME()`. |
| D5 | 0 | Seed em C# (`new Random(42)`) + `SqlBulkCopy` com escala configurável (padrão: ~30k clientes, 1,5k produtos, ~300k pedidos, ~750k itens, ~300k pagamentos). | Rápido, reproduzível e suficiente para gerar lentidão real sem travar o CI/Testcontainers. |
| D6 | 0 | `CauseCode` como enum fechado (`blocking`, `slow_query`, `missing_index`, `table_growth`, `job_failure`, `stock_payment_mismatch`, `duplicate_records`, `volume_shift`, `external_dependency`, `deployment_config`, `other`). "Não sei" é status (`insufficient_evidence`), não causa. | Facilita avaliação objetiva (cause@1, cause@3, unknown) e impede strings livres inconsistentes. |
| D7 | 0 | `CopilotDb` criado com EF Core `EnsureCreated`. | Opção mais simples para projeto pessoal local sem histórico de migrações em produção. |
| D8 | 0 | Usar `OllamaSharp` para Ollama em `Microsoft.Extensions.AI` (`Microsoft.Extensions.AI.Ollama` foi descontinuado segundo documentação oficial). | Recomendação oficial da Microsoft. |
| D9 | 0 | Embeddings locais com `nomic-embed-text` (768 dims, ~274 MB no Ollama) pré-computados em `data/embeddings/*.json` com hash SHA-256 por item. | Único download previsto; permite testes e CI offline sem depender do Ollama rodando. |
| D10 | 0 | Modelo de chat para avaliação: `gemma3:12b` (já instalado), temperatura 0, seed fixa, `num_ctx=8192`. Fallback para `gemma3:4b` apenas se dev passar de 6 h projetadas. | Aproveita o modelo mais forte já instalado na RTX 4070 Ti SUPER (16 GB). |
| D11 | 0 | Fallback quando a IA falha: se o planner falhar, usar união de `relatedDiagnostics` dos incidentes retornados (máx. 4); se a hipótese falhar, retornar status `ai_unavailable` com incidentes + diagnósticos + aviso. | Cumpre a decisão fechada 9 com comportamento previsível. |
| D12 | 0 | Nome fictício da loja: `BrightCart`. | 100% inventado e já adotado no repositório desde a Fase 0. |
| D13 | 0 | `BudgetGuardChatClient` com tabela `LlmUsage` em `CopilotDb` protege o provedor pago (desabilitado por padrão). | Garante que nenhuma chamada paga ocorra sem habilitação e orçamento explícitos. |
| D14 | 0 | Script `scripts/verify.ps1 -Sprint N` exige árvore git limpa, clona `HEAD` em `artifacts/verify/...` e grava saída literal + exit codes em `docs/evidence/sprint-N.txt`. | Evidência auditável e reproduzível em clone limpo. |
| D15 | 0 | Não usar FluentAssertions; usar assertions nativas do xUnit v3. | Evita dependência de licença comercial e mantém menos pacotes. |
| D16 | 0 | Fixar `OllamaSharp` em `5.5.3` e `Microsoft.Extensions.AI*` em `10.11.1`, com `CentralPackageTransitivePinningEnabled=true` e `Microsoft.Bcl.Cryptography` em `10.0.16`. | Mantém todo o grafo `Microsoft.Extensions.*` na série `10.x` LTS e corrige vulnerabilidade alta `GHSA-jhxf-6qff-p2jg` sem suprimir auditoria NuGet. |
| D17 | 0 | Habilitar `"test": { "runner": "Microsoft.Testing.Platform" }` no `global.json`. | Obrigatório no .NET 10 SDK ao usar `xunit.v3` 4.0.4 (VSTest target não é mais suportado). |
| D18 | 1 | Usar `SeedScale.Test` (10k clientes, 500 produtos, 120k pedidos) na fixture de integração e `SeedScale.Default` (30k/1,5k/300k) no `Evals setup`. | Mantém a suíte de integração em ~31s com SQL Server real e volume suficiente para scans/DMVs. |
| D19 | 1 | Implementar `volume-shift` movendo pedidos das últimas 2 h simuladas com backup em `ops.VolumeShiftBackup` (em vez de apagar). | Torna liga/desliga idempotente e sem perda de dados do seed. |
| D20 | 1 | Embutir `db/shop/001-schema.sql` como `EmbeddedResource` em `IncidentCopilot.Infrastructure`. | Fonte única do schema sem depender do diretório corrente em Testcontainers ou clones limpos. |
| D21 | 2 | Expor apenas `GET /api/diagnostics` no Sprint 2; adiar `POST /api/analyses` (e não expor execução avulsa `POST /api/diagnostics/{id}/runs`) para o Sprint 6. | Mantém a superfície HTTP mínima conforme a seção 6 do prompt. |
| D22 | 2 | `DiagnosticRunner` solicita `@maxRows = effectiveMaxRows + 1` (201) e para a leitura em 200 linhas. | Detecta truncamento com precisão e marca `Status = RowLimit` sem trazer linhas extras. |
| D23 | 2 | Ignorar dicas de índice ausente com `ImpactScore < 500` em `MissingIndexDiagnostic.Interpret` e usar `CHARINDEX` em vez de `LIKE` com colchetes. | Evita falso positivo de 1 seek isolado e elimina bug de wildcard de `[...]` no T-SQL. |
| D24 | 3 | Selecionar `vector` (SQL Server 2025 native `VECTOR(768)` + `EF.Functions.VectorDistance("cosine")`) como modo padrão de busca. | Empatou com `hybrid` em Recall@5 (`30/30`) e MRR (`0.961`), superou `text` (`0.883`), e é mais simples. Registrado em `ADR-0004`. |
| D25 | 3 | Manter embeddings pré-computados de `nomic-embed-text` (768 dims) commitados em `data/embeddings/*.json` com hash SHA-256 validado em teste. | Garante reprodutibilidade offline em CI/testes sem precisar de Ollama rodando. |
