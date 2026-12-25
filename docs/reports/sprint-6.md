# Relatório — Sprint 6 (API, Tela e Observabilidade)

- **Data:** 2026-12-25
- **Commit verificado:** `b76f4f029db276fd93a36430fcc9e285f6cfa9fe`
- **Evidência literal:** [docs/evidence/sprint-6.txt](../evidence/sprint-6.txt)
- **SDK .NET:** `10.0.405`

## Feito

- **Endpoints minimal API** em `src/IncidentCopilot.Api/Program.cs`:
  - `GET /health`
  - `GET /api/diagnostics` (lista os 8 diagnósticos)
  - `POST /api/analyses` (validação 20..4000 chars -> 400 `ValidationProblem`; rate limiter janela fixa `"analyses"` -> 429 `application/problem+json`)
  - `GET /api/analyses/{id:guid}` (200 ou 404 `application/problem+json`)
- **Erros padronizados:** `AddProblemDetails()`, `UseExceptionHandler()`, `UseStatusCodePages()`.
- **Somente localhost:** `LoopbackGuard.ValidateUrls` falha no startup para qualquer URL wildcard ou não-loopback (padrão `http://127.0.0.1:5080` em `appsettings.json`).
- **Tela simples em Razor Pages** (`Pages/Index.cshtml` + `Index.cshtml.cs`): autocontida (sem CDN externo), exibe descrição, serviço opcional, status, aviso (`ai_unavailable`), hipóteses ranqueadas com citações e evidência, motivo/faltantes de `insufficient_evidence`, incidentes parecidos e diagnósticos executados.
- **OpenTelemetry:**
  - `IncidentCopilotTelemetry.ActivitySource` (`"IncidentCopilot"`) emitindo spans por etapa: `analysis.search`, `analysis.plan`, `analysis.diagnostic`, `analysis.hypothesize`, `analysis.validate`.
  - `AddAspNetCoreInstrumentation()` e exportador OTLP opcional (`OTEL_EXPORTER_OTLP_ENDPOINT`).
  - `UseOpenTelemetry(configure: c => c.EnableSensitiveData = false)` no `IChatClient`.
- **Testes** (`LoopbackGuardTests` e `ApiIntegrationTests` com `WebApplicationFactory` + `OpenTelemetry.Exporter.InMemory`):
  - Valida 200/400/404/429, HTML da Razor Page, presença dos 5 spans de etapa e **garantia de que nenhuma tag exportada contém o texto do incidente**.

## Não feito (fora do escopo)

- Login/autenticação (mitigado por binding restrito a loopback + rate limiting).
- Deploy em nuvem / Azure / Kubernetes.

## Desvios e Observações

- `LoopbackGuardTests` ficou em `IncidentCopilot.IntegrationTests` (sem `[Collection("SqlServer")]`) para manter `IncidentCopilot.UnitTests` livre da dependência do ASP.NET Web SDK.

## Riscos

- Em caso de exposição manual atrás de proxy reverso sem autenticação, a API ficaria aberta (o `LoopbackGuard` impede exposição direta acidental, não proxies externos).

## Testes (conforme `docs/evidence/sprint-6.txt`)

- `dotnet restore --locked-mode`: `EXIT_CODE=0`
- `dotnet build -warnaserror --no-restore`: `EXIT_CODE=0` (0 aviso, 0 erro)
- `dotnet test --no-build`: `EXIT_CODE=0` — **total: 80, falhou: 0, concluído com êxito: 80, ignorados: 0** (duração: 1m 08s 509ms)
- `git status --short` (no clone limpo): `EXIT_CODE=0` (vazio)
