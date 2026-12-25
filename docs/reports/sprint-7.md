# Relatório — Sprint 7 (Fechamento)

- **Data:** 2026-12-25
- **Commit verificado:** `4cc6d1fc70fb16d052fb38553a85063e33a8831a`
- **Evidência literal:** [docs/evidence/sprint-7.txt](../evidence/sprint-7.txt)
- **SDK .NET:** `10.0.405`

## Feito

- **Autorrevisão completa** (segurança, segredos, código morto, testes fracos, promessas do README):
  - `.env` confirmado fora do git (`git ls-files .env` vazio).
  - Scan de segredos hardcoded em `src/`, `tests/`, `db/`, `compose.yaml` e `.env.example`: **nenhuma ocorrência**.
  - Scan de testes pulados (`Skip =`): **nenhuma ocorrência**.
  - Scan de `NotImplementedException` / `TODO:`: **nenhuma ocorrência**.
  - Todos os números de `README.md` e `docs/VIDEO.md` alinhados literalmente com `docs/results/retrieval.json`, `docs/results/eval/dev-run.json`, `docs/results/eval/final-run.json` e `docs/RESULTADOS.md`.
- **`README.md` (inglês)** completo com problema, arquitetura (diagrama Mermaid), garantias de segurança, tabelas de resultados com tamanhos de amostra e intervalos de Wilson 95%, limitações, comandos para rodar localmente, índice de docs e aviso explícito de projeto pessoal com dados fictícios (**BrightCart**).
- **`docs/VIDEO.md` (pt-BR)** com roteiro de 2 minutos cronometrado.
- **`docs/PARA-O-JOAO.md`** e **`docs/RESPOSTAS.md`** finalizados (3 decisões por sprint de 0 a 7, 6 funções centrais com arquivo e teste exatos, 15 perguntas sem resposta + gabarito separado).

## Não feito / Limitações Conhecidas

- CI no GitHub Actions (`.github/workflows/ci.yml`) não foi executado remotamente porque não há repositório remoto configurado.
- Nenhuma chamada paga à OpenAI foi feita (provedor permanece desabilitado por padrão).

## Testes (conforme `docs/evidence/sprint-7.txt`)

- `dotnet restore --locked-mode`: `EXIT_CODE=0`
- `dotnet build -warnaserror --no-restore`: `EXIT_CODE=0` (0 aviso, 0 erro)
- `dotnet test --no-build`: `EXIT_CODE=0` — **total: 80, falhou: 0, concluído com êxito: 80, ignorados: 0** (duração: 1m 09s 220ms)
- `git status --short` (no clone limpo): `EXIT_CODE=0` (vazio)
