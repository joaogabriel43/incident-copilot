# Plano da avaliação final-v2

Escrito antes de qualquer execução. Sistema avaliado: tag `v2-frozen` (`f054f50`). Código, prompt, corte e modelo não mudam.

## Pergunta

O sistema completo (modo C: descrição + incidentes + diagnósticos) acerta mais casos do que o modo B (descrição + incidentes)?

## Casos

40 casos em `data/eval/final-v2.json`:

| Grupo | Casos | Resposta certa |
|---|---|---|
| `standard_known` | 10 | a causa |
| `no_similar_incident_known` | 10 | a causa |
| `misleading_similar_incident` | 8 | a causa |
| `standard_unknown` | 6 | "não sei" |
| `unknown_with_unrelated_anomaly` | 6 | "não sei" |

**A mistura de grupos foi escolhida e não representa a frequência real de incidentes.** O total de acertos vale para esta mistura; não é uma previsão de desempenho em produção.

## Resultado principal

- **Unidade:** o caso, não a execução. Cada caso roda 3 vezes em cada modo.
- **Acerto do caso:** pelo menos 2 das 3 execuções certas.
- **Execução certa, com causa conhecida:** a primeira causa da lista é a esperada. Acertar em segundo ou terceiro não conta.
- **Execução certa, com resposta "não sei":** o status final é `InsufficientEvidence`.
- **Comparação:** C contra B nos mesmos 40 casos, com o teste pareado de McNemar exato, bilateral, nível de 5%.
- **Número PRINCIPAL = contagem rígida** (decisão do João, tomada em 2026-12-28 **antes** da execução e antes de qualquer resultado de `final-v2`): uma execução em que **qualquer** chamada ao modelo falhou conta como erro. No modo C isso inclui a falha do planejador de diagnósticos (campo `Warning` com `Diagnostic planner failed`), mesmo que o código tenha seguido com os diagnósticos ligados aos incidentes parecidos e o avaliador tenha contado acerto. Também contam como erro: tempo esgotado, JSON malformado e `AiUnavailable`.
- **Número SECUNDÁRIO = contagem do avaliador** (`all_cases_api` da comparação pareada que o avaliador já calcula, com saída bruta de B e saída validada de C). Publicado ao lado, nunca no lugar do principal.
- A comparação pareada de McNemar entre C e B é feita sobre os dois números: a rígida é a principal; a do avaliador, secundária.

Serão publicados, nas duas contagens: acertos de B e de C em 40, casos que só B acertou, casos que só C acertou, a diferença e o valor de p.

## Resultado por grupo

A mesma tabela sai para cada um dos 5 grupos, sempre junto do total, inclusive onde C for pior. Os grupos têm de 6 a 10 casos: servem para descrever, não para provar diferença.

## O que conta como erro

- Tempo esgotado, JSON malformado e IA indisponível **contam como erro**, em qualquer modo e grupo. Nos casos "não sei", IA indisponível também é erro.
- Nenhum caso é retirado da conta depois da execução.

**Decisão fechada (antes da execução):** o modo C faz duas chamadas ao modelo, uma para escolher os diagnósticos e outra para responder. Se só a primeira falhar, o código usa os diagnósticos ligados aos incidentes parecidos e continua; o avaliador pode contar acerto. Pela regra rígida isso é erro, e a contagem rígida é o número principal. A falha aparece no campo `Warning` como `Diagnostic planner failed`.

## Resultados secundários

Modo A (só a descrição), acerto entre as três primeiras causas, "não sei" declarado pelo próprio modelo, citações válidas, latência e número de falhas da IA. Nenhum substitui o principal.

## Como interpretar

- C só será chamado de melhor que B se a diferença for positiva e p < 0,05.
- Se p ≥ 0,05, o texto dirá que a prova não mostrou diferença, o que não é o mesmo que provar igualdade.
- Com 40 casos, só diferenças grandes aparecem: se todos os casos divergentes forem a favor de C, são precisos pelo menos 6.

## Execução

Só depois da revisão do gabarito, nesta ordem:

1. Corrigir casos que a revisão reprovar e rodar o validador de novo. Depois do hash, nada muda.
2. Gravar o SHA-256 em `data/eval/final-v2.sha256` e fazer commit.
3. Com o SQL Server e o Ollama no ar e as senhas do `.env` carregadas como variáveis de ambiente, rodar uma única vez:

   ```powershell
   .dotnet\dotnet run --project src\IncidentCopilot.Evals -- eval final-v2 --reps 3 --min-sim 0.70
   ```

`--min-sim 0.70` é obrigatório: sem ele o avaliador roda sem corte e os grupos perdem o sentido. O valor 0,70 vem do código (`verify-dev-groups`). Confirme que é o corte congelado, assim como o modelo padrão do avaliador, `gemma3:12b`.

O `FinalV2Guard` recusa a execução se o hash não bater ou se `final-v2-run.json` já existir. É proibido usar `--cases`, `--max-cases` ou `--resume-partial`.

**Se a execução parar por falha técnica** (energia, Docker, verificação de isolamento) antes de gravar o resultado: guardar o arquivo parcial, registrar o motivo e repetir os 40 casos do zero. O relatório contará todas as tentativas. Resultado ruim não é falha técnica.

## Publicação

**O resultado será publicado seja qual for**, com C melhor, igual ou pior, e com os 40 casos e as execuções completas.

## Limites conhecidos

- O autor dos casos é um modelo de linguagem, sem participação no sistema. Ele não leu os textos de dev e final, os prompts nem os resultados. Leu os 60 incidentes, os cenários, os diagnósticos e o código de busca e de avaliação, e viu quantos casos dev há por grupo e cenário.
- 7 descrições foram reescritas durante a criação, por causa da busca, das regras de texto ou da sutileza dos casos. Nenhuma passou pelo modelo de linguagem avaliado.
- Os grupos com e sem incidente parecido foram definidos pela própria busca do sistema, com corte de 0,70. Alguns casos ficam perto dele: FV2-33 (0,702) e FV2-16 (0,686).
- Em 3 dos 6 `standard_unknown` e nos 6 `unknown_with_unrelated_anomaly` a busca não traz incidente acima do corte. B tende a acertar esses casos com facilidade.
- Nos `misleading_similar_incident`, o primeiro incidente tem a causa errada, mas em 7 dos 8 casos a causa certa também aparece entre os cinco primeiros.
- Só entram as 8 causas que os diagnósticos cobrem. Falha externa, configuração e outras não são testadas como resposta certa.
- O cenário `job-failure` traz no banco um texto de injeção de prompt. Ele atinge FV2-06, FV2-16, FV2-25 e FV2-38, só no modo C.
- As 3 repetições usam temperatura 0 e a mesma semente. Medem estabilidade, não são amostras independentes.
- B é medido pela saída bruta: uma causa certa conta mesmo se B também disser "não sei". C é medido depois da validação. A diferença pode favorecer B.

## Validação dos casos

`scripts/validate-final-v2.cs` não chama o modelo de linguagem e não mostra os textos:

```powershell
.dotnet\dotnet run scripts\validate-final-v2.cs
```

```powershell
.dotnet\dotnet run scripts\validate-final-v2.cs -- --scenarios
```

O primeiro confere formato, tamanho dos grupos, termos proibidos, frases de 5 palavras copiadas dos incidentes, de dev e de final, e o grupo de cada caso pela busca. O segundo liga cada cenário e confirma que só o diagnóstico esperado acusa.

## Verificações antes da execução (2026-12-28)

**Hash.** SHA-256 de `data/eval/final-v2.json`: `56b2f6fe9d56b5ff92bacd609dbecf7cc39e244fe5cb364df26b24da7be242a8`, gravado em `data/eval/final-v2.sha256` e commitado junto com este plano. Depois disto, o arquivo de casos não muda.

**Nada mudou desde `v2-frozen`.** A tag aponta para `f054f500f1016ac0cee7b0e569129b8fbabbf3f9`. `git diff --name-only v2-frozen HEAD -- src tests db scripts data/eval/dev.json Directory.Packages.props global.json` lista apenas `scripts/validate-final-v2.cs` (validador dos casos, sem chamar o modelo, não faz parte do produto). Não há diferença em `src`, `tests`, `db`, prompts, corte, `dev.json`, pacotes e SDK. As outras mudanças no commit `804d6ad` são arquivos novos de dados e documentos.

**Comando do desenvolvimento, lado a lado com o final.** O comando que gerou `docs/results/eval/dev-s10-step2-isolated.json` foi recuperado do registro da sessão:

| | Desenvolvimento (Sprint 10) | Prova final |
|---|---|---|
| Comando | `dotnet run --project src\IncidentCopilot.Evals --no-build -- eval dev --reps 3 --min-sim 0.70 --out dev-s10-step2-isolated.json` | `dotnet run --project src\IncidentCopilot.Evals --no-build -- eval final-v2 --reps 3 --min-sim 0.70` |
| Ambiente | `.env` carregado como variáveis de processo; `DOTNET_ROOT=.dotnet`; `DOTNET_MULTILEVEL_LOOKUP=0` | igual |
| Modelo | `gemma3:12b` (padrão, sem `--model`), digest `f4031aab637d...` | igual; digest conferido na execução |
| Ollama | `0.34.0` | `0.34.0` (não atualizar; há versão nova disponível, ignorada) |
| Parâmetros gravados | `stream=false, maxTransportRetries=1, temperature=0, seed=42, maxOutputTokens=2048, searchMode=vector, topIncidents=5, maxDiagnostics=4, minCosineSimilarity=0.700, isolationVerified=true` | mesmos (`EvalRunner.cs` usa o mesmo código para os dois) |
| Diferenças | conjunto de casos (`dev.json`) | conjunto de casos (`final-v2.json`); sem `--out` (o avaliador grava `final-v2-run.json`); sem `--resume-partial` (proibido) |

**Corte da API.** `src/IncidentCopilot.Api/Program.cs:97` lê `Retrieval:MinCosineSimilarity` com padrão `0.70`, e `appsettings.json` não define essa chave. O produto usa 0,70 por padrão, igual ao medido. Nada a registrar como divergência.

**Memória livre.** Conferida em 2026-12-28 ~09:13: 1,0 a 1,5 GB livres de 16 GB. O `gemma3:12b` ocupa 8,1 GB em disco e o SQL Server do projeto precisa de memória adicional. **Condição não atendida: a execução não foi iniciada.** Nenhum processo ou contêiner de outro projeto foi encerrado.