# Relatório — Sprint 0 (Fundação)

- **Data:** 2026-12-25
- **Commit verificado:** `9b93984521ed8e29381477ba5a69b5e7f642369a`
- **Evidência literal:** [docs/evidence/sprint-0.txt](../evidence/sprint-0.txt)
- **SDK .NET:** `10.0.405` (instalado localmente em `.\.dotnet\`)

## Feito

- `AGENTS.md` consolidado como fonte única das regras e `CLAUDE.md` apontando para ele.
- 3 ADRs criados em `docs/adr/`:
  - `0001-closed-sql-diagnostic-catalog.md` (catálogo fechado de 8 diagnósticos + permissões mínimas documentadas).
  - `0002-ai-behind-interface-meai.md` (`Microsoft.Extensions.AI`, 3 provedores, pipeline linear, sem Semantic Kernel e sem framework de agentes).
  - `0003-two-databases-shopdb-copilotdb.md` (`ShopDb` e `CopilotDb` com logins separados).
- `docs/ARCHITECTURE.md` com diagramas Mermaid, contratos HTTP/JSON, tabela dos 8 diagnósticos, cenários e comparação com 5 ferramentas parecidas (links verificados com HTTP 200 na Fase 0).
- Documentos de controle criados: `docs/STATUS.md`, `docs/DECISOES.md`, `docs/BACKLOG.md`, `docs/PARA-O-JOAO.md`, `docs/RESPOSTAS.md`.
- Solução `IncidentCopilot.slnx` com 6 projetos (`Core`, `Infrastructure`, `Api`, `Evals`, `UnitTests`, `IntegrationTests`), Central Package Management (`Directory.Packages.props`), lock files (`packages.lock.json`), `Nullable`, `TreatWarningsAsErrors`, `.editorconfig`, `global.json`.
- Infraestrutura local e automação: `compose.yaml` (`incident-copilot`, SQL Server 2025 em `127.0.0.1:14333`), `.env.example`, `scripts/dev-up.ps1`, `scripts/verify.ps1` e `.github/workflows/ci.yml`.
- Contratos base no `Core` (`CauseCode`, enums, contratos de análise/diagnóstico e interfaces) e primeiros testes reais.

## Não feito (escopo dos próximos sprints)

- Schema, seeder e cenários plantados em `ShopDb` (Sprint 1).
- Implementação dos 8 diagnósticos SQL, runner e auditoria (Sprint 2).
- Base de 60 incidentes e busca texto/vetor/híbrida (Sprint 3).
- Pipeline completo com IA e testes de prompt injection (Sprint 4).
- Conjunto de avaliação 25/15 e execução com Ollama (Sprint 5).
- Endpoints completos, Razor Pages e OpenTelemetry (Sprint 6).
- CI no GitHub Actions não foi executado porque não há repositório remoto configurado.

## Desvios e Ajustes Técnicos

- `OllamaSharp` fixado em `5.5.3` (em vez de `5.5.7`) para manter o grafo `Microsoft.Extensions.AI` na série `10.x` (compatível com `Microsoft.Extensions.*` 10.0.16).
- `CentralPackageTransitivePinningEnabled=true` habilitado com `Microsoft.Bcl.Cryptography` fixado em `10.0.16` para eliminar vulnerabilidade alta conhecida (`GHSA-jhxf-6qff-p2jg`) presente na versão transitiva `10.0.15`.
- `global.json` configurado com `"test": { "runner": "Microsoft.Testing.Platform" }`, exigido pelo `xunit.v3` 4.0.4 no .NET 10 SDK.
- `scripts/verify.ps1` ajustado (`9b93984`) para tratar saída de progresso no `stderr` do `git clone` no Windows PowerShell 5.1 sem abortar por causa de `$ErrorActionPreference = 'Stop'`.

## Riscos

- `compose.yaml` e `Testcontainers.MsSql` ainda não foram executados com a imagem `mcr.microsoft.com/mssql/server:2025-latest` neste ambiente (será validado no Sprint 1).
- `VIEW SERVER PERFORMANCE STATE` (documentado no ADR-0001) expõe texto de queries de outras sessões; aceitável apenas na sandbox fictícia.

## Testes (conforme `docs/evidence/sprint-0.txt`)

- `dotnet restore --locked-mode`: `EXIT_CODE=0`
- `dotnet build -warnaserror --no-restore`: `EXIT_CODE=0` (0 aviso, 0 erro)
- `dotnet test --no-build`: `EXIT_CODE=0` — **total: 16, falhou: 0, concluído com êxito: 16, ignorados: 0** (duração: 2s 928ms)
- `git status --short` (no clone limpo): `EXIT_CODE=0` (vazio)
