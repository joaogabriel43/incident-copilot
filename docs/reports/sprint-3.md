# Relatório — Sprint 3 (Incidentes Parecidos)

- **Data:** 2026-12-25
- **Commit verificado:** `09e5d4c53e78621c50c3589885fa7fe6f91b87cc`
- **Evidência literal:** [docs/evidence/sprint-3.txt](../evidence/sprint-3.txt)
- **SDK .NET:** `10.0.405`

## Feito

- Módulos puros no `Core` (`src/IncidentCopilot.Core/Retrieval/`):
  - `Bm25Index` (k1=1.5, b=0.75 sobre título, sintomas e tags).
  - `RankFusion.Reciprocal` (RRF `k=60`, retornando `MatchedBy`).
  - `TextOverlap.SharedShingles` (n-gramas normalizados para detectar vazamento textual).
  - `RetrievalMetrics` (Recall@5, MRR e distância de cosseno).
  - `DeterministicFakeEmbeddingGenerator` (para testes offline).
- Base fictícia `data/incidents.json` com **60 incidentes** (`INC-0001..INC-0060`) cobrindo as 8 causas diagnosticáveis + `external_dependency`, `deployment_config` e `other`, incluindo pares confusores (mesmo sintoma de timeout com causas diferentes) e paráfrases.
- `data/retrieval-queries.json` com **30 consultas parafraseadas**, validadas por teste com **zero** shingles de 6 palavras em comum com qualquer incidente (30 × 60 pares).
- Download único do modelo `nomic-embed-text:latest` (~274 MB, digest `0a109f422b47...`) no Ollama e geração pré-computada de embeddings 768-dim em `data/embeddings/incidents.json` e `data/embeddings/queries.json` com hash SHA-256 por item (validado por teste unitário).
- Coluna nativa **`VECTOR(768)`** do SQL Server 2025 mapeada no EF Core 10 (`SqlVector<float>`) em `CopilotDbContext.Incidents`, consultada via `EF.Functions.VectorDistance("cosine", ...)` em `HybridIncidentSearch`.
- Benchmark executado (`docs/results/retrieval.json` e `docs/results/retrieval.md`) e registrado em [ADR-0004](../adr/0004-retrieval-mode.md):
  - `text` (BM25): **30/30** (100,0%), **MRR = 0,883**
  - `vector` (cosine): **30/30** (100,0%), **MRR = 0,961**
  - `hybrid` (RRF `k=60`): **30/30** (100,0%), **MRR = 0,961**
  - Modo padrão selecionado: **`vector`** (empate no topo em Recall@5 e MRR; mais simples).
- Teste de integração `RetrievalIntegrationTests` recarrega os 60 incidentes no SQL Server 2025 (Testcontainers) e comprova que a busca nativa `VECTOR_DISTANCE` reproduz exatamente as métricas do benchmark.

## Não feito (escopo dos próximos sprints)

- Pipeline completo de análise com IA, `CitationValidator` e testes de prompt injection (Sprint 4).
- Conjunto de avaliação 25/15 congelado com hash e execução com `gemma3:12b` (Sprint 5).

## Desvios e Observações

- Com 60 incidentes e 30 consultas limpas, o Recall@5 saturou em `30/30` nos três modos (efeito teto). A diferenciação ocorreu no MRR (`0,961` vs `0,883`). Esse limite foi registrado honestamente no ADR-0004.
- `docs/results/retrieval.md` imprimiu decimais com vírgula por causa da cultura do SO; os números brutos em `retrieval.json` e no ADR-0004 estão em formato invariante.

## Riscos

- Consultas ad-hoc fora do conjunto pré-computado exigem o servidor Ollama rodando (`nomic-embed-text`). Em CI/testes usamos os vetores commitados ou o embedder determinístico falso.

## Testes (conforme `docs/evidence/sprint-3.txt`)

- `dotnet restore --locked-mode`: `EXIT_CODE=0`
- `dotnet build -warnaserror --no-restore`: `EXIT_CODE=0` (0 aviso, 0 erro)
- `dotnet test --no-build`: `EXIT_CODE=0` — **total: 56, falhou: 0, concluído com êxito: 56, ignorados: 0** (duração: 51s 140ms)
- `git status --short` (no clone limpo): `EXIT_CODE=0` (vazio)
